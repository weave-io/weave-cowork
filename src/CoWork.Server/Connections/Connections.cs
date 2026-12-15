using System.Collections.Concurrent;
using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.DataProtection;

namespace CoWork.Server;

public record KindSetupBody(Dictionary<string, string>? Settings, string? Secret);

/// <summary>
/// Connections' commands and their routes (admins only): set a kind up (ConnectionKindSetUp, its secret encrypted in <see cref="ServerSecrets"/>),
/// connect (the browser goes to the kind's connect page; the kind's callback says which account, ConnectionAdded) and disconnect
/// (ConnectionRemoved). Every connection is the company's: added once by an admin, connected as the company, never through one person's login.
/// </summary>
public static class Connections
{
    /// <summary>Where a kind's connect page sends the admin back (a GitHub App's Setup URL).</summary>
    public const string CallbackPath = "/api/connections/callback";

    static long Me(HttpContext c) => long.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static ITimeLimitedDataProtector States(IDataProtectionProvider dp) => dp.CreateProtector("CoWork.Connections.Connect").ToTimeLimitedDataProtector();

    public static string CallbackUrl(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}{CallbackPath}";

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/connections").RequireAuthorization();

        // the Connections dialog: the kinds an admin can connect, the company's connections and what each reaches, and the projects using them.
        // ?reach=false leaves out what each reaches, which asks the service itself: Settings › Get started only needs to know a git host is connected.
        api.MapGet("", async (HttpContext ctx, Db db, ConnectionKinds kinds, ConnectionReach reach, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "reach")] bool? askReach) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            var live = ConnectionKinds.Live(c);
            var rows = new List<object>();
            foreach (var con in live)
            {
                var kind = kinds.Find(con.Kind);
                var (resources, error) = kind is null ? (null, "This server doesn't know this kind of connection any more.")
                    : askReach == false ? (null, null) : await reach.Get(c, kind, con, ctx.RequestAborted);
                rows.Add(new
                {
                    id = con.Id, kind = con.Kind, kindName = kind?.Name ?? con.Kind, group = kind?.Group, icon = (kind as IPackageKind)?.Package.IconData, account = con.Account, addedAt = con.AddedAt,
                    summary = kind?.Summary(con), noun = kind is null ? null : resources?.Count == 1 ? kind.ResourceNoun.One : kind.ResourceNoun.Many,
                    addedBy = con.AddedBy is { } by ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@by", new { by }) : null,
                    reaches = resources?.Count, error,
                });
            }
            return Results.Ok(new
            {
                kinds = kinds.All.Select(k => new
                {
                    id = k.Id, name = k.Name, group = k.Group, description = k.Description, setUp = kinds.Setup(c, k) is { Secret: not null },
                    icon = (k as IPackageKind)?.Package.IconData, shipsWithCoWork = (k as IPackageKind)?.Package.ShipsWithCoWork,
                    setupNote = k.SetupNote,
                    fields = k.SetupFields.Select(f => new { id = f.Id, label = f.Label, hint = f.Hint, secret = f.Secret, multiline = f.Multiline }),
                }),
                connections = rows,
                projects = UsedBy(c, kinds, live),
                callbackUrl = CallbackUrl(ctx),
            });
        });

        // set a kind up, once, before its first connection (again to change its app or its key)
        api.MapPut("/kinds/{kind}", (string kind, KindSetupBody b, HttpContext ctx, Db db, IEventStore store, ConnectionKinds kinds, ServerSecrets secrets) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            if (kinds.Find(kind) is not { } k) return Err(404, "There's no such kind of connection.");
            var settings = k.SetupFields.Where(f => !f.Secret).ToDictionary(f => f.Id, f => (b.Settings?.GetValueOrDefault(f.Id) ?? "").Trim());
            var secret = b.Secret?.Trim();
            if (k.CheckSetup(settings, secret) is { } why) return Err(400, why);
            var sealedSecret = secrets.Protect(ConnectionKinds.SecretKey(k.Id), secret!);       // before the decision: it may run again
            store.Append(d =>
            {
                ServerSecrets.Write(d, ConnectionKinds.SecretKey(k.Id), sealedSecret);
                return new[] { new NewEvent($"connection-kind-{k.Id}", "ConnectionKindSetUp", new { kind = k.Id, settings }, me) };
            });
            return Results.Ok(new { ok = true });
        });

        // Connect: the admin's browser goes to the kind's connect page (a GitHub App's install page), which sends it back to the callback
        api.MapGet("/{kind}/authorize", (string kind, HttpContext ctx, Db db, ConnectionKinds kinds, IDataProtectionProvider dp) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            if (kinds.Find(kind) is not { } k) return Err(404, "There's no such kind of connection.");
            if (kinds.Setup(c, k) is not { Secret: not null } setup) return Err(400, $"Set {k.Name} up first.");
            var state = States(dp).Protect($"{k.Id}|{me}", TimeSpan.FromMinutes(30));
            return Results.Redirect(k.ConnectUrl(setup, state, CallbackUrl(ctx)));
        });

        api.MapGet("/callback", async (HttpContext ctx, Db db, IEventStore store, ConnectionKinds kinds, ConnectionSecrets connectionSecrets, IDataProtectionProvider dp, ILogger<ConnectionKinds> log) =>
        {
            var me = Me(ctx);
            static IResult Back(string query) => Results.Redirect("/?" + query);
            string kindId; long by;
            try
            {
                var parts = States(dp).Unprotect(ctx.Request.Query["state"].ToString()).Split('|');
                kindId = parts[0]; by = long.Parse(parts[1]);
            }
            catch (Exception) { return Back("connection-error=" + Uri.EscapeDataString("That connect link has expired or isn't this server's. Connect the service again.")); }
            IConnectionKind k; KindSetup setup;
            using (var c = db.Open())
            {
                if (by != me || !Access.IsAdmin(c, me)) return Back("connection-error=" + Uri.EscapeDataString("Only the admin who started connecting can finish it."));
                if (kinds.Find(kindId) is not { } found || kinds.Setup(c, found) is not { } s) return Back("connection-error=" + Uri.EscapeDataString("That kind of connection isn't set up."));
                k = found; setup = s;
            }
            ConnectedAccount account;
            var callback = ctx.Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString());
            callback["redirect_uri"] = CallbackUrl(ctx);           // a kind that exchanges a code says where the code was sent
            try { account = await k.CompleteAsync(setup, callback, ctx.RequestAborted); }
            catch (ConnectionException e)
            {
                log.LogWarning("connecting {Kind} didn't finish: {Message}", k.Name, e.Message);
                return Back("connection-error=" + Uri.EscapeDataString(e.Message));
            }
            store.Append(d =>
            {
                // the same account connected again is the connection it already is
                // (connecting it again replaced its secret in the service, so the new one is kept)
                if (d.Scalar<long?>("SELECT id FROM connections WHERE kind=@kind AND external_id=@ext AND removed_at IS NULL", new { kind = k.Id, ext = account.ExternalId }) is { } existing)
                {
                    if (account.Secret is { } again) ServerSecrets.Write(d, ConnectionKinds.ConnectionSecretKey(existing), connectionSecrets.Protect(existing, again));
                    return Array.Empty<NewEvent>();
                }
                var id = d.NextId("connections");
                // the connection's own secret (a refresh token), encrypted, in the same commit and never in the event
                if (account.Secret is { } secret) ServerSecrets.Write(d, ConnectionKinds.ConnectionSecretKey(id), connectionSecrets.Protect(id, secret));
                return new[] { new NewEvent($"connection-{id}", "ConnectionAdded", new { connectionId = id, kind = k.Id, account = account.Account, externalId = account.ExternalId }, me) };
            });
            return Back("connected=" + Uri.EscapeDataString(k.Name));
        });

        // Add a repository, in a project's settings: what the company's connections reach, for its leads to pick from (a query: no events)
        app.MapGet("/api/projects/{id:long}/repositories/available", async (long id, HttpContext ctx, Db db, ConnectionKinds kinds, ConnectionReach reach) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
            if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads or an admin can add a repository.");
            var have = c.Query<string>("SELECT resource FROM standing_access WHERE project_id=@id", new { id }).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var list = new List<object>(); var errors = new List<string>();
            foreach (var con in ConnectionKinds.Live(c))
            {
                if (kinds.Find(con.Kind) is not { GitHost: not null } kind) continue;
                var (resources, error) = await reach.Get(c, kind, con, ctx.RequestAborted);
                if (resources is null) { errors.Add($"{kind.Name} · {con.Account}: {error}"); continue; }
                list.AddRange(resources.Select(r => new { resource = r.Id, name = r.Name, url = $"https://{kind.GitHost}/{r.Id}", defaultBranch = r.DefaultBranch ?? "main", isPrivate = r.Private,
                    connection = $"{kind.Name} · {con.Account}", inProject = have.Contains(r.Id) }));
            }
            return Results.Ok(new { repositories = list, errors });
        }).RequireAuthorization();

        // Disconnect: agents can't use it any more; access through it ends (Access ends)
        api.MapDelete("/{id:long}", (long id, HttpContext ctx, Db db, IEventStore store, ConnectionReach reach, CredentialBroker broker) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            var found = false;
            store.Append(d =>
            {
                found = d.Scalar<int>("SELECT COUNT(*) FROM connections WHERE id=@id AND removed_at IS NULL", new { id }) > 0;
                if (found) ServerSecrets.Remove(d, ConnectionKinds.ConnectionSecretKey(id));     // its refresh token goes with it
                return found ? new[] { new NewEvent($"connection-{id}", "ConnectionRemoved", new { connectionId = id }, me) } : Array.Empty<NewEvent>();
            });
            reach.Forget(id); broker.Forget(id);
            return found ? Results.Ok(new { ok = true }) : Err(404, "No such connection.");
        });
    }

    /// <summary>The projects using the company's connections: each project, the repositories a connection reaches (from Projects'
    /// WorkspaceAdded), and its tools (Linear's Checkout team, from Projects' ProjectToolAdded).</summary>
    static IEnumerable<object> UsedBy(Microsoft.Data.Sqlite.SqliteConnection c, ConnectionKinds kinds, List<ConnectionRow> live) =>
        c.Query<(long Id, string Name)>("SELECT id, name FROM projects ORDER BY name")
            .Select(p => new
            {
                id = p.Id, name = p.Name,
                resources = c.Query<string?>("SELECT url FROM workspaces WHERE project_id=@id AND kind='repository' ORDER BY id", new { id = p.Id })
                    .Select(GitAddress.Parse).OfType<GitAddress>()
                    .Where(a => kinds.ForGitHost(a.Host) is { } k && live.Any(l => l.Kind == k.Id && a.Path.StartsWith(l.Account + "/", StringComparison.OrdinalIgnoreCase)))
                    .Select(a => a.Path)
                    .Concat(ProjectTools.Of(c, p.Id).Select(t => (t, kind: live.FirstOrDefault(l => l.Id == t.ConnectionId) is { } l ? kinds.Find(l.Kind) : null))
                        .Where(x => x.kind is IToolKind).Select(x => $"{ProjectTools.Possessive(x.kind!.Name)} {((IToolKind)x.kind).Named(x.t.Resource, x.t.Name)}"))
                    .ToList(),
            })
            .Where(p => p.resources.Count > 0);
}

/// <summary>What connections reach, asked of their kinds and kept for a minute, so opening a dialog twice doesn't ask the service twice.</summary>
public sealed class ConnectionReach(ConnectionKinds kinds)
{
    public static TimeSpan KeepFor = TimeSpan.FromMinutes(1);
    readonly ConcurrentDictionary<long, (DateTime At, IReadOnlyList<Resource> Resources)> _seen = new();

    /// <summary>What the connection reaches, or why that couldn't be asked.</summary>
    public async Task<(IReadOnlyList<Resource>? Resources, string? Error)> Get(Microsoft.Data.Sqlite.SqliteConnection c, IConnectionKind kind, ConnectionRow connection, CancellationToken ct)
    {
        if (_seen.TryGetValue(connection.Id, out var hit) && DateTime.UtcNow - hit.At < KeepFor) return (hit.Resources, null);
        if (kinds.Setup(c, kind) is not { } setup) return (null, $"{kind.Name} isn't set up on this server.");
        try
        {
            var list = await kind.ReachAsync(setup, connection, ct);
            _seen[connection.Id] = (DateTime.UtcNow, list);
            return (list, null);
        }
        catch (ConnectionException e) { return (null, e.Message); }
    }

    public void Forget(long connectionId) => _seen.TryRemove(connectionId, out _);
}
