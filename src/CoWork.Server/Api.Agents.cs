using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

public static partial class Api
{
    /// <summary>Splits "opencode acp" into ["opencode","acp"]; double quotes keep an argument together.</summary>
    public static string[] ParseCommand(string s)
    {
        var parts = new List<string>(); var cur = new System.Text.StringBuilder(); var q = false; var any = false;
        foreach (var ch in s)
        {
            if (ch == '"') { q = !q; any = true; }
            else if (char.IsWhiteSpace(ch) && !q) { if (any || cur.Length > 0) parts.Add(cur.ToString()); cur.Clear(); any = false; }
            else cur.Append(ch);
        }
        if (any || cur.Length > 0) parts.Add(cur.ToString());
        return parts.ToArray();
    }

    /// <summary>The words under /settings/agents/ that are Settings' own addresses (New agent's "new"), not an agent's page there: refused as a new
    /// agent's handle. Keep it the same as web/src/settings.ts's reservedAgentHandles. An agent already called one keeps it (its page is at
    /// /settings/agents/@&lt;handle&gt;).</summary>
    static readonly HashSet<string> ReservedAgentHandles = ["new"];

    static void MapAgents(RouteGroupBuilder api, RouteGroupBuilder authed)
    {
        authed.MapPost("/agents", async (AgentBody b, HttpContext ctx, Db db, Realtime rt, IEventStore store, ModelProviderKinds kinds) =>
        {
            if (Renamed(b.Workspace, "workspace", "agentFolder") is { } renamed) return renamed;
            var me = Me(ctx);
            var handle = (b.Handle ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (!HandleRx.IsMatch(handle)) return Err(400, "Agent names are 2–31 characters: lowercase letters, numbers, - and _.");
            if (ReservedAgentHandles.Contains(handle)) return Err(400, $"@{handle} is the address of New agent in Settings. Pick another name.");
            var teamAgent = b.Placement == "pool";
            // one CoWork knows how to make (the built-in librarian) is an ordinary team agent, and there is one at a time
            if (b.BuiltIn is not null && b.BuiltIn != BuiltInLibrarian.Name) return Err(400, "CoWork has no built-in agent by that name.");
            if (b.BuiltIn is not null && !teamAgent) return Err(400, "The built-in librarian is a team agent.");
            // a team agent runs one harness profile; one made without naming it (as before profiles) gets the one its image says
            var profile = teamAgent ? (b.HarnessProfile is { } named ? HarnessProfiles.Find(named) : HarnessProfiles.Of(null, b.Image)) : null;
            if (teamAgent && profile is null) return Err(400, "Pick a harness: OpenCode 2.4.1, Claude Code or your own image.");
            // a built-in harness named brings its own command; without one named, the command typed (as before profiles)
            var cmd = b.HarnessProfile is not null && profile is { OwnImage: false } ? profile.Command : ParseCommand(string.IsNullOrWhiteSpace(b.HarnessCommand) ? "opencode acp" : b.HarnessCommand);
            if (cmd.Length == 0) return Err(400, "Add the harness command.");
            var image = profile is null ? null : !string.IsNullOrWhiteSpace(b.Image) ? b.Image.Trim() : profile.OwnImage ? Sandboxes.DefaultImage : profile.Image;
            if (teamAgent)
            {
                // a team agent runs on the server's pools and spends the server's model access: an admin makes it
                using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can add a team agent.");
                if (string.IsNullOrWhiteSpace(b.Model)) return Err(400, "Pick the model it asks the gateway for.");
            }
            else if (string.IsNullOrWhiteSpace(b.AgentFolder)) return Err(400, "Add the agent folder it works in.");
            var code = Tokens.NewCode();
            long id = 0; var taken = false; var builtInTaken = false; string? misfit = null;
            store.Append(d =>
            {
                taken = d.Scalar<int>("SELECT COUNT(*) FROM members WHERE handle=@handle", new { handle }) > 0;
                if (taken) return Array.Empty<NewEvent>();
                builtInTaken = b.BuiltIn is not null && d.Scalar<int>("SELECT COUNT(*) FROM agents a JOIN members m ON m.id=a.member_id WHERE a.built_in=@builtIn AND m.removed=0", new { builtIn = b.BuiltIn }) > 0;
                if (builtInTaken) return Array.Empty<NewEvent>();
                // a team agent's calls go to the model provider it names; one that names none gets the server's first (there may be none yet)
                var provider = teamAgent ? b.ModelProviderId ?? d.Scalar<long?>("SELECT MIN(id) FROM model_providers WHERE removed=0") : null;
                misfit = teamAgent ? Misfit(d, kinds, profile!, provider, b.Model!.Trim(), named: b.ModelProviderId is not null) : null;
                if (misfit is not null) return Array.Empty<NewEvent>();
                id = d.NextId("members");
                var created = new NewEvent($"agent-{id}", "AgentCreated", teamAgent
                    ? new
                    {
                        agentId = id, handle, displayName = string.IsNullOrWhiteSpace(b.DisplayName) ? handle : b.DisplayName.Trim(), ownerId = me,
                        about = b.About ?? "", instructions = b.Instructions ?? "", harnessCommand = cmd, workspace = (string?)null, recordToolOutput = false,
                        placement = "pool", image, model = b.Model!.Trim(), modelProviderId = provider, harnessProfile = profile!.Id,
                        builtIn = b.BuiltIn,           // "librarian": the built-in librarian (a stored name: it stays)
                    }
                    : (object)new
                    {
                        agentId = id, handle, displayName = string.IsNullOrWhiteSpace(b.DisplayName) ? handle : b.DisplayName.Trim(), ownerId = me,
                        about = b.About ?? "", instructions = b.Instructions ?? "", harnessCommand = cmd, workspace = b.AgentFolder!.Trim(), recordToolOutput = false,
                    }, me);
                if (teamAgent) return new[] { created };          // nobody connects a team agent: a pool starts it when a thread needs it
                var expires = Db.Now() + 10 * 60_000;
                d.Execute("INSERT OR REPLACE INTO runner_secrets(agent_id, token_hash, code_hash) VALUES (@id, NULL, @h)", new { id, h = Tokens.Hash(code) });
                return new[] { created, new NewEvent($"agent-{id}", "EnrolmentCodeIssued", new { agentId = id, expiresAt = expires }, me, CausedByIndex: 0) };
            });
            if (taken) return Err(409, b.BuiltIn is not null ? $"@{handle} is taken. Give the librarian another name." : "That name is taken.");
            if (builtInTaken) return Err(409, "The built-in librarian is already set up.");
            if (misfit is not null) return Err(400, misfit);
            await rt.ToAll("bootstrap-changed");
            if (teamAgent) return Results.Ok(new { agentId = id, handle, teamAgent = true });
            return Results.Ok(CodeResponse(ctx, id, code, handle));
        });

        // the agents CoWork knows how to make (the built-in librarian), for the card in Settings › Agents: whether it's set up, and what its form
        // starts from
        authed.MapGet("/agents/built-in", (HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            var librarian = BuiltInLibrarian.Find(c);
            return Results.Ok(new
            {
                librarian = new
                {
                    agentId = librarian?.Id, handle = librarian?.Handle ?? BuiltInLibrarian.Handle,
                    displayName = librarian?.DisplayName ?? BuiltInLibrarian.DisplayName, about = BuiltInLibrarian.About, instructions = BuiltInLibrarian.Instructions,
                },
            });
        });

        // the harnesses a team agent can run: what the dialog offers (the server knows a profile by its name, template and API; the runner, how)
        authed.MapGet("/agents/harness-profiles", (HttpContext ctx, Db db) =>
        {
            using (var c = db.Open()) if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            return Results.Ok(HarnessProfiles.All.Select(p => new { id = p.Id, label = p.Label, image = p.Image, apis = p.Apis, ownImage = p.OwnImage }));
        });

        // an agent's settings, for its owner or an admin (the instructions aren't in the member list)
        authed.MapGet("/agents/{id:long}", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!CanAdminAgent(c, id, Me(ctx))) return Err(403, "Only the agent's owner or an admin can do that.");
            var m = Q.Member(c, id)!;
            return Results.Ok(new { id, handle = m.Handle, displayName = m.DisplayName, about = m.About ?? "", instructions = m.Instructions ?? "",
                harnessCommand = string.Join(' ', JsonSerializer.Deserialize<string[]>(m.HarnessCommand!)!.Select(a => a.Any(char.IsWhiteSpace) ? $"\"{a}\"" : a)), agentFolder = m.AgentFolder,
                placement = m.Placement, image = m.Image, model = m.Model, modelProviderId = m.IsTeamAgent ? ModelProviders.ForAgent(c, id).Provider?.Id : null, harnessProfile = m.IsTeamAgent ? HarnessProfiles.Of(m.HarnessProfile, m.Image).Id : null,
                recordToolOutput = c.ExecuteScalar<int>("SELECT record_tool_output FROM agents WHERE member_id=@id", new { id }) == 1 });
        });

        // the projects an agent is enabled in, each with its boundary, for its page in Settings: everyone sees the ones they're in; an admin and its
        // owner see them all
        authed.MapGet("/agents/{id:long}/projects", (long id, HttpContext ctx, Db db, RunnerRegistry runners, Sandboxes sandboxes) =>
        {
            using var c = db.Open();
            var agent = Q.Member(c, id);
            if (agent is null || agent.Kind != "agent" || agent.Removed) return Err(404, "No such agent.");
            return Results.Ok(AgentProjects.For(c, agent, Me(ctx), runners.IsOnline(id), sandboxes.IdleSeconds()));
        });

        // edit an agent; new threads use the new settings, running sessions keep theirs
        authed.MapPut("/agents/{id:long}", async (long id, AgentEditBody b, HttpContext ctx, Db db, Realtime rt, IEventStore store, ModelProviderKinds kinds) =>
        {
            if (Renamed(b.Workspace, "workspace", "agentFolder") is { } renamed) return renamed;
            var me = Me(ctx);
            MemberRow agent;
            using (var c = db.Open())
            {
                if (!CanAdminAgent(c, id, me)) return Err(403, "Only the agent's owner or an admin can do that.");
                agent = Q.Member(c, id)!;
            }
            var teamAgent = agent.IsTeamAgent;
            var profile = teamAgent ? b.HarnessProfile is { } named ? HarnessProfiles.Find(named) : HarnessProfiles.Of(agent.HarnessProfile, agent.Image) : null;
            if (teamAgent && profile is null) return Err(400, "Pick a harness: OpenCode 2.4.1, Claude Code or your own image.");
            // a built-in harness named brings its own command, and its own image when the agent moves to it
            var cmd = b.HarnessProfile is not null && profile is { OwnImage: false } ? profile.Command : ParseCommand(b.HarnessCommand ?? "");
            if (cmd.Length == 0) return Err(400, "Add the harness command.");
            var image = !teamAgent ? null : !string.IsNullOrWhiteSpace(b.Image) ? b.Image.Trim() : b.HarnessProfile is not null && !profile!.OwnImage ? profile.Image : null;
            if (!teamAgent && string.IsNullOrWhiteSpace(b.AgentFolder)) return Err(400, "Add the agent folder it works in.");
            string? misfit = null;
            store.Append(d =>
            {
                // the harness, the provider and the model still fit, whichever of them changed
                if (teamAgent && (b.HarnessProfile is not null || b.ModelProviderId is not null || b.Model is not null))
                {
                    var current = d.Query<(long? Provider, string? Model)>("SELECT provider_id, model FROM agent_models WHERE agent_id=@id", new { id }).FirstOrDefault();
                    var model = string.IsNullOrWhiteSpace(b.Model) ? current.Model ?? agent.Model ?? "" : b.Model.Trim();
                    misfit = Misfit(d, kinds, profile!, b.ModelProviderId ?? current.Provider, model, named: b.ModelProviderId is not null);
                    if (misfit is not null) return Array.Empty<NewEvent>();
                }
                return new[] { new NewEvent($"agent-{id}", "AgentEdited", new
                {
                    agentId = id, displayName = string.IsNullOrWhiteSpace(b.DisplayName) ? null : b.DisplayName.Trim(), about = b.About ?? "", instructions = b.Instructions ?? "",
                    harnessCommand = cmd, workspace = b.AgentFolder?.Trim(), recordToolOutput = b.RecordToolOutput,
                    image, model = teamAgent ? b.Model?.Trim() : null, modelProviderId = teamAgent ? b.ModelProviderId : null,
                    harnessProfile = teamAgent ? b.HarnessProfile is null ? null : profile!.Id : null,
                }, me) };
            });
            if (misfit is not null) return Err(400, misfit);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });

        // a fresh one-time code for an agent whose runner needs to (re)connect
        authed.MapPost("/agents/{id:long}/code", (long id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            string handle;
            using (var c = db.Open())
            {
                if (!CanAdminAgent(c, id, me)) return Err(403, "Only the agent's owner or an admin can do that.");
                var agent = Q.Member(c, id)!;
                if (agent.IsTeamAgent) return Err(409, NoRunnerForATeamAgent);
                handle = agent.Handle;
            }
            var code = Tokens.NewCode();
            store.Append(d =>
            {
                d.Execute("INSERT INTO runner_secrets(agent_id, code_hash) VALUES (@id,@h) ON CONFLICT(agent_id) DO UPDATE SET code_hash=@h", new { id, h = Tokens.Hash(code) });
                return new[] { new NewEvent($"agent-{id}", "EnrolmentCodeIssued", new { agentId = id, expiresAt = Db.Now() + 10 * 60_000 }, me) };
            });
            return Results.Ok(CodeResponse(ctx, id, code, handle));
        });

        authed.MapPost("/agents/{id:long}/disconnect", async (long id, HttpContext ctx, Db db, Realtime rt, RunnerRegistry runners, IHubContext<RunnerHub> hub, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (!CanAdminAgent(c, id, me)) return Err(403, "Only the agent's owner or an admin can do that.");
                // a team agent has no runner of its own: a pool starts a sandbox for each of its threads, with a thread token
                if (Q.Member(c, id)!.IsTeamAgent) return Err(409, "A team agent has no runner to disconnect: a pool runs its threads.");
            }
            store.Append(d =>
            {
                d.Execute("UPDATE runner_secrets SET token_hash=NULL WHERE agent_id=@id", new { id });
                return new[] { new NewEvent($"agent-{id}", "TokenRevoked", new { agentId = id }, me) };
            });
            await CutOff(id, runners, hub);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });

        authed.MapDelete("/agents/{id:long}", async (long id, HttpContext ctx, Db db, Realtime rt) =>
        {
            using (var c = db.Open())
                if (!CanAdminAgent(c, id, Me(ctx))) return Err(403, "Only the agent's owner or an admin can do that.");
            await RemoveAgent(id, Me(ctx), db, rt);
            return Results.Ok(new { ok = true });
        });

        // a runner trades its one-time code for a token
        api.MapPost("/runner/enrol", async (EnrolRequest r, Db db, Realtime rt, IEventStore store) =>
        {
            var token = Tokens.NewToken();
            var codeHash = Tokens.Hash((r.Code ?? "").Trim().ToUpperInvariant());
            string? error = null; var status = 400; long agentId = 0; string handle = "";
            store.Append(d =>
            {
                error = null; status = 400;
                // "a code is used once and only before it expires" is decided here, inside the write, so two runners can't both use it
                var row = d.Query<EnrolRow>(
                    @"SELECT a.member_id AS id, m.handle, COALESCE(a.code_expires,0) AS exp, COALESCE(a.placement,'runner') AS placement FROM runner_secrets rs
                      JOIN agents a ON a.member_id=rs.agent_id JOIN members m ON m.id=a.member_id
                      WHERE rs.code_hash=@codeHash AND m.removed=0", new { codeHash }).FirstOrDefault();
                if (row is null) { error = "That code isn't valid. It may have been used already."; return Array.Empty<NewEvent>(); }
                // a code issued for a team agent before /code refused one: no runner speaks for a team agent
                if (row.Placement == "pool") { error = NoRunnerForATeamAgent; status = 409; return Array.Empty<NewEvent>(); }
                if (row.Exp < Db.Now()) { error = "That code has expired. Ask for a new one."; return Array.Empty<NewEvent>(); }
                agentId = row.Id; handle = row.Handle;
                d.Execute("UPDATE runner_secrets SET token_hash=@t, code_hash=NULL WHERE agent_id=@agentId", new { t = Tokens.Hash(token), agentId });
                return new[] { new NewEvent($"agent-{agentId}", "RunnerEnrolled", new { agentId, host = r.Host }, agentId) };
            });
            if (error is not null) return Err(status, error);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new EnrolResponse(agentId, handle, token));
        });
    }

    /// <summary>
    /// Why a team agent's harness, model provider and model don't fit, or null when they do: the provider is on the server, it serves an API the
    /// harness speaks (no translation between Anthropic's and OpenAI's, decided 14 December 2026), and the model is one it listed at its last
    /// check (when that check listed any). With no provider yet it fits: it gets the first one added.
    /// </summary>
    static string? Misfit(IDecisionContext d, ModelProviderKinds kinds, HarnessProfile profile, long? providerId, string model, bool named)
    {
        if (providerId is not { } pid) return null;
        var provider = d.Query<ModelProviderRow>("SELECT * FROM model_providers WHERE id=@pid AND removed=0", new { pid }).FirstOrDefault();
        if (provider is null) return named ? "That model provider isn't on this server." : null;
        if (kinds.Get(provider.Kind) is not { } kind || HarnessProfiles.ApiWith(profile, kind.Apis) is null)
            return $"{profile.Label} needs a model provider that speaks {GatewayApis.Label(profile.Apis[0])}, and {provider.DisplayName} doesn't.";
        if (provider.ModelList is { Count: > 0 } models && !models.Contains(model)) return $"{provider.DisplayName} has no model called {model}.";
        return null;
    }

    sealed class EnrolRow { public long Id { get; set; } public string Handle { get; set; } = ""; public long Exp { get; set; } public string Placement { get; set; } = "runner"; }

    /// <summary>A team agent's threads run in sandboxes on a pool, each with its own thread token: no runner connects to it.</summary>
    const string NoRunnerForATeamAgent = "A team agent has no runner to connect: a pool runs its threads.";

    static object CodeResponse(HttpContext ctx, long id, string code, string? handle = null) =>
        new { agentId = id, handle, code, expiresInMinutes = 10, command = $"cowork-runner connect {ctx.Request.Scheme}://{ctx.Request.Host} --code {code}" };

    internal static bool CanAdminAgent(Microsoft.Data.Sqlite.SqliteConnection c, long agentId, long me)
    {
        var owner = c.QueryFirstOrDefault<long?>("SELECT owner_id FROM agents WHERE member_id=@agentId", new { agentId });
        return owner is not null && Access.IsActivePerson(c, me) && (owner == me || Access.IsAdmin(c, me));
    }

    static async Task CutOff(long agentId, RunnerRegistry runners, IHubContext<RunnerHub> hub)
    {
        var conn = runners.ConnectionOf(agentId);
        if (conn is not null) { await hub.Clients.Client(conn).SendAsync("Revoked"); runners.ForceRemove(agentId); }
    }

    /// <summary>Takes an agent out: its turns end, its secrets are cleared, and one event says so (the projections drop its token, runner and channel places).</summary>
    public static async Task RemoveAgent(long id, long? by, Db db, Realtime rt)
    {
        var runners = rt.Services.GetRequiredService<RunnerRegistry>();
        var hub = rt.Services.GetRequiredService<IHubContext<RunnerHub>>();
        var store = rt.Services.GetRequiredService<IEventStore>();
        rt.Services.GetRequiredService<Dispatcher>().AbandonAgent(id, "the agent was removed");
        await rt.Services.GetRequiredService<Sandboxes>().StopAll(id, null, "the agent was removed");       // a team agent's tokens stop working at once
        store.Append(d =>
        {
            d.Execute("UPDATE runner_secrets SET token_hash=NULL, code_hash=NULL WHERE agent_id=@id", new { id });
            return new[] { new NewEvent($"agent-{id}", "AgentRemoved", new { agentId = id }, by) };
        });
        await CutOff(id, runners, hub);
        await rt.ToAll("bootstrap-changed");
    }
}
