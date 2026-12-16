using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

public record PoolBody(string? Name);
public record ModelsBody(string? Kind, string? BaseUrl, string? ApiKey);
/// <param name="ArchiveDoneSeconds">"Archive a done thread after" (thread archive); <paramref name="RetentionSeconds"/> is its old name, from when
/// it kept a done thread's volume, still taken.</param>
public record SandboxSettingsBody(int? IdleSeconds, int? RetentionSeconds = null, int? ArchiveDoneSeconds = null);

public static partial class Api
{
    static void MapPools(RouteGroupBuilder api, RouteGroupBuilder authed)
    {
        // Where agents run → Add a pool: a one-time code and the command to run on the pool's machine
        authed.MapPost("/pools", (PoolBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var code = Tokens.NewCode();
            long id = 0; string name = ""; string? refused = null;
            store.Append(d =>
            {
                refused = null;
                id = d.NextId("pools");
                name = string.IsNullOrWhiteSpace(b.Name) ? $"pool-{id:00}" : b.Name.Trim().ToLowerInvariant();
                if (!HandleRx.IsMatch(name)) { refused = "Pool names are 2–31 characters: lowercase letters, numbers, - and _."; return Array.Empty<NewEvent>(); }
                if (d.Scalar<int>("SELECT COUNT(*) FROM pools WHERE name=@name", new { name }) > 0) { refused = "There's already a pool with that name."; return Array.Empty<NewEvent>(); }
                d.Execute("INSERT OR REPLACE INTO pool_secrets(pool_id, token_hash, code_hash) VALUES (@id, NULL, @h)", new { id, h = Tokens.Hash(code) });
                return new[] { new NewEvent($"pool-{id}", "PoolCreated", new { poolId = id, name, expiresAt = Db.Now() + 10 * 60_000 }, me) };
            });
            if (refused is not null) return Err(400, refused);
            return Results.Ok(PoolCode(ctx, id, name, code));
        });

        authed.MapPost("/pools/{id:long}/code", (long id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            string? name;
            using (var c = db.Open())
            {
                if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
                name = c.ExecuteScalar<string?>("SELECT name FROM pools WHERE id=@id AND removed=0", new { id });
            }
            if (name is null) return Err(404, "No such pool.");
            var code = Tokens.NewCode();
            store.Append(d =>
            {
                d.Execute("INSERT INTO pool_secrets(pool_id, code_hash) VALUES (@id,@h) ON CONFLICT(pool_id) DO UPDATE SET code_hash=@h", new { id, h = Tokens.Hash(code) });
                return new[] { new NewEvent($"pool-{id}", "PoolCodeIssued", new { poolId = id, expiresAt = Db.Now() + 10 * 60_000 }, me) };
            });
            return Results.Ok(PoolCode(ctx, id, name, code));
        });

        // a pool trades its one-time code for a token that can only receive sandbox commands and report state
        api.MapPost("/pools/enrol", async (PoolEnrolRequest r, IEventStore store, Realtime rt) =>
        {
            var token = Tokens.NewToken();
            var codeHash = Tokens.Hash((r.Code ?? "").Trim().ToUpperInvariant());
            string? error = null; long poolId = 0; var name = ""; string serverId = "";
            var slots = Math.Clamp(r.Slots, 1, 64);
            store.Append(d =>
            {
                error = null;
                var row = d.Query<(long Id, string Name, long? Exp)>("SELECT p.id, p.name, p.code_expires FROM pool_secrets ps JOIN pools p ON p.id=ps.pool_id WHERE ps.code_hash=@codeHash AND p.removed=0", new { codeHash }).FirstOrDefault();
                if (row.Name is null) { error = "That code isn't valid. It may have been used already."; return Array.Empty<NewEvent>(); }
                if ((row.Exp ?? 0) < Db.Now()) { error = "That code has expired. Ask for a new one."; return Array.Empty<NewEvent>(); }
                poolId = row.Id; name = row.Name;
                d.Execute("UPDATE pool_secrets SET token_hash=@t, code_hash=NULL WHERE pool_id=@poolId", new { t = Tokens.Hash(token), poolId });
                var evs = new List<NewEvent>();
                // the server's id, made once: a pool names what it makes after it, so a new server on the same address never meets an old one's volumes
                serverId = d.Scalar<string?>("SELECT value FROM settings WHERE key='server_id'") ?? "";
                if (serverId.Length == 0) { serverId = Guid.NewGuid().ToString("N")[..12]; evs.Add(new NewEvent("server", "ServerIdAssigned", new { serverId })); }
                evs.Add(new NewEvent($"pool-{poolId}", "PoolEnrolled", new { poolId, host = r.Host, slots, memoryMb = r.MemoryMb > 0 ? r.MemoryMb : (long?)null }));
                return evs;
            });
            if (error is not null) return Err(400, error);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new PoolEnrolResponse(poolId, name, token, serverId));
        });

        authed.MapDelete("/pools/{id:long}", async (long id, HttpContext ctx, Db db, IEventStore store, PoolRegistry pools, IHubContext<PoolHub> hub, Realtime rt, Sandboxes sandboxes) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var removed = false;
            store.Append(d =>
            {
                removed = false;
                if (d.Scalar<int>("SELECT COUNT(*) FROM pools WHERE id=@id AND removed=0", new { id }) == 0) return Array.Empty<NewEvent>();
                removed = true;
                d.Execute("UPDATE pool_secrets SET token_hash=NULL, code_hash=NULL WHERE pool_id=@id", new { id });
                return new[] { new NewEvent($"pool-{id}", "PoolRemoved", new { poolId = id }, me) };
            });
            if (pools.Get(id)?.Connection is { } conn) { await hub.Clients.Client(conn).SendAsync("Revoked"); pools.Remove(id, conn); }
            if (removed) await sandboxes.OnPoolRemoved(id);           // its sandboxes can't come back: each thread says so
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });

        // Start afresh: a sandbox whose pool was removed starts as a new one elsewhere (anyone who can see the thread); what waited goes to it
        authed.MapPost("/sandboxes/{id:long}/afresh", async (long id, HttpContext ctx, Db db, Sandboxes sandboxes) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                var channel = c.ExecuteScalar<long?>("SELECT t.channel_id FROM sandboxes s JOIN threads t ON t.root_id=s.thread_id WHERE s.id=@id", new { id });
                if (channel is not { } ch || !Access.CanSee(c, ch, me)) return Err(404, "No such sandbox.");
            }
            return await sandboxes.StartAfresh(id, me) ? Results.Ok(new { ok = true }) : Err(409, "That sandbox isn't lost, so there's nothing to start afresh.");
        });

        // Where agents run: the runners people connected (one per personal agent) and the pools, with their slots and sandboxes
        authed.MapGet("/where", (HttpContext ctx, Db db, RunnerRegistry runners, PoolRegistry pools, BuildVersion server) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var personal = c.Query<MemberRow>(Q.MemberSelect + " WHERE m.kind='agent' AND m.removed=0 AND COALESCE(a.placement,'runner')='runner' ORDER BY m.handle").ToList();
            var runnerRows = personal.Select(a => new
            {
                agentId = a.Id, handle = a.Handle, host = a.RunnerHost, online = runners.IsOnline(a.Id), connected = a.HasToken,
                owner = a.OwnerId is { } o ? Q.Member(c, o)?.DisplayName : null, ownerId = a.OwnerId,
                lastSeen = c.ExecuteScalar<long?>("SELECT last_seen FROM agents WHERE member_id=@id", new { id = a.Id }),
                version = RunnerVersions.OfAgent(c, server, a.Id),          // which build it said it is, beside the server's (Hosting)
            }).ToList();
            var poolRows = c.Query<PoolRow>("SELECT * FROM pools WHERE removed=0 ORDER BY id").Select(p =>
            {
                var live = pools.Get(p.Id);
                // an offline pool also lists what waits for it and what's stopped there: their workspaces are on it
                var states = p.OfflineSince is null ? "('starting','resuming','running','suspending')" : "('starting','resuming','running','suspending','waiting','offline','suspended','kept')";
                var sandboxes = c.Query(@"SELECT s.id, s.thread_id, s.state, s.agent_id, s.image, m.handle, ch.name AS channel, sm.display_name AS starter
                        FROM sandboxes s JOIN members m ON m.id=s.agent_id
                        LEFT JOIN threads t ON t.root_id=s.thread_id LEFT JOIN channels ch ON ch.id=t.channel_id LEFT JOIN members sm ON sm.id=t.started_by
                        WHERE s.pool_id=@id AND s.state IN " + states + " ORDER BY s.id", new { id = p.Id })
                    .Select(s => new { id = (long)s.id, threadId = (long)s.thread_id, state = (string)s.state, agent = (string)s.handle, channel = (string?)s.channel,
                        title = ThreadList.TitleFor(c, (long)s.thread_id), startedBy = (string?)s.starter,
                        waiting = c.ExecuteScalar<int>(Deliveries.QueuedIn, new { agentId = (long)s.agent_id, stream = $"thread-{(long)s.thread_id}" }),
                        image = (string?)s.image,
                        // which build its runner said it is (its image's), beside the server's; only while it runs: a stopped one starts from the image again
                        version = (string)s.state is "running" or "suspending" ? RunnerVersions.OfSandbox(c, server, (long)s.id) : null }).ToList();
                var waiting = c.ExecuteScalar<int>("SELECT COUNT(*) FROM sandboxes WHERE state='waiting'");
                return new
                {
                    id = p.Id, name = p.Name, host = p.Host, slots = live?.Slots ?? p.Slots, memoryMb = p.MemoryMb, online = live is not null, enrolled = p.EnrolledAt is not null,
                    busy = sandboxes.Count(s => s.state is "starting" or "resuming" or "running" or "suspending"), sandboxes, waiting, lastSeen = p.LastSeen, offlineSince = p.OfflineSince,
                    version = RunnerVersions.OfPool(c, server, p.Id),
                };
            }).ToList();
            return Results.Ok(new { runners = runnerRows, pools = poolRows });
        });

        // Server settings: the first model provider (as the screen before there were several shows it), and how long a sandbox may sit idle
        authed.MapGet("/settings/server", (HttpContext ctx, Db db, ServerSecrets secrets) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            string? S(string k) => c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key=@k", new { k });
            var first = ModelProviders.Find(c, ModelProviderProjection.FirstProvider);
            var key = secrets.Read(c, ServerSecrets.ModelApiKey);          // whether there is one, never the key itself
            return Results.Ok(new
            {
                models = new { kind = first?.Kind, baseUrl = first?.BaseUrl ?? "", hasKey = key.Value is not null, keyUnreadable = key.Unreadable,
                    copilotSignedIn = Gateway.CopilotGitHubToken() is not null },
                sandboxes = new { idleSeconds = int.TryParse(S("sandbox_idle_seconds"), out var s) ? s : Sandboxes.DefaultIdleSeconds,
                    archiveDoneSeconds = ArchiveTimers.DoneSeconds(c) },
            });
        });

        // the one provider, as the screen before there were several sets it: provider 1 (ModelProviderSet, its stored name). Kept as an alias for
        // a release; Server settings → Models now adds providers through /settings/models/providers.
        authed.MapPut("/settings/models", (ModelsBody b, HttpContext ctx, Db db, IEventStore store, ServerSecrets secrets) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var kind = b.Kind ?? "";
            if (kind is not (Gateway.OpenAiCompatible or Gateway.Copilot)) return Err(400, "Pick an OpenAI-compatible provider or GitHub Copilot on this machine.");
            var baseUrl = (b.BaseUrl ?? "").Trim().TrimEnd('/');
            if (kind == Gateway.OpenAiCompatible && !Uri.TryCreate(baseUrl, UriKind.Absolute, out _)) return Err(400, "Add the provider's base URL, like https://openrouter.ai/api/v1.");
            if (kind == Gateway.Copilot && Gateway.CopilotGitHubToken() is null) return Err(400, "This machine isn't signed in to GitHub Copilot in OpenCode (opencode auth login).");
            // the key goes to the server's secrets, encrypted, and never into an event
            var key = kind == Gateway.OpenAiCompatible && !string.IsNullOrWhiteSpace(b.ApiKey) ? secrets.Protect(ServerSecrets.ModelApiKey, b.ApiKey.Trim()) : null;
            store.Append(d =>
            {
                if (key is not null) ServerSecrets.Write(d, ServerSecrets.ModelApiKey, key);
                if (kind == Gateway.Copilot) ServerSecrets.Remove(d, ServerSecrets.ModelApiKey);
                return new[] { new NewEvent("server", "ModelProviderSet", new { kind, baseUrl = kind == Gateway.Copilot ? "" : baseUrl }, me) };
            });
            return Results.Ok(new { ok = true });
        });

        authed.MapPut("/settings/sandboxes", (SandboxSettingsBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var archiveDone = b.ArchiveDoneSeconds ?? b.RetentionSeconds;
            if (b.IdleSeconds is null && archiveDone is null) return Err(400, "Say the idle time, when a done thread is archived, or both.");
            if (b.IdleSeconds is < 5 or > 7 * 24 * 3600) return Err(400, "The idle time is between 5 seconds and 7 days.");
            if (archiveDone is < 5 or > 365 * 24 * 3600) return Err(400, "A done thread is archived after between 5 seconds and a year.");
            var evs = new List<NewEvent>();
            if (b.IdleSeconds is { } idle) evs.Add(new NewEvent("server", "SandboxIdleSet", new { seconds = idle }, me));
            // stored as SandboxRetentionSet (its name from when it kept a done thread's volume): "Archive a done thread after"
            if (archiveDone is { } after) evs.Add(new NewEvent("server", "SandboxRetentionSet", new { seconds = after }, me));
            store.Append(evs);
            return Results.Ok(new { ok = true });
        });
    }

    static object PoolCode(HttpContext ctx, long id, string name, string code) =>
        new { poolId = id, name, code, expiresInMinutes = 10, command = $"cowork-runner pool connect {ctx.Request.Scheme}://{ctx.Request.Host} --code {code} --slots 2 --memory 1500M" };
}

public class PoolRow
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Host { get; set; }
    public int Slots { get; set; }
    public long? MemoryMb { get; set; }
    public long? EnrolledAt { get; set; }
    public long? LastSeen { get; set; }
    public long? OfflineSince { get; set; }
}
