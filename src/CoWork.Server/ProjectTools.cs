using System.Security.Claims;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record ProjectToolBody(long ConnectionId, string? Resource);
public record ProjectToolWritesBody(bool Writes);

/// <summary>
/// A project's tools (Projects; access on demand, slice 4): the resources of the company's tool connections a lead picks for the project, a
/// Linear team, read by default, with "Agents may write". They are the project's standing access for tools (Connections' view,
/// <c>standing_tools</c>): its agents read them without asking, and write without asking only when writes are on; anything else is an ask.
/// A project has no accounts of its own. Commands, leads and admins only, each an event on the project's stream:
/// <list type="bullet">
/// <item>Add a tool: ProjectToolAdded (read; the resource must be one a live tool connection reaches);</item>
/// <item>Agents may write: ProjectToolWritesChanged;</item>
/// <item>Remove a tool: ProjectToolRemoved.</item>
/// </list>
/// </summary>
public static class ProjectTools
{
    static long Me(HttpContext c) => long.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    public static string Possessive(string name) => name.EndsWith('s') ? name + "'" : name + "'s";
    static string Company(SqliteConnection c) => c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='server_name'") ?? "The company";

    /// <summary>A row of a project's tools (standing_tools).</summary>
    public sealed class Row
    {
        public long ProjectId { get; set; }
        public long ConnectionId { get; set; }
        public string Resource { get; set; } = "";
        public string Name { get; set; } = "";
        public string? ResourceKey { get; set; }
        public int Writes { get; set; }
        public long? AddedBy { get; set; }
    }

    public static List<Row> Of(SqliteConnection c, long project) =>
        c.Query<Row>("SELECT * FROM standing_tools WHERE project_id=@project ORDER BY added_at, name", new { project }).ToList();

    /// <summary>Projects' event: the tool joins the project (a lead's pick, or "for the project" on an ask).</summary>
    public static NewEvent Added(long project, long connection, Resource r, bool writes, long? by) =>
        new($"project-{project}", "ProjectToolAdded", new { projectId = project, connectionId = connection, resource = r.Id, name = r.Name, key = r.Key, writes }, by);

    /// <summary>Decided 15 December 2026: a server that had projects with tools before account-wide existed gives each of them its connections'
    /// account-wide resource, read, once, so nothing that worked stops (what names no team was readable then). A lead can remove it.</summary>
    public static void GiveAccountWideToProjectsWithTools(IEventStore store, ConnectionKinds kinds) => store.Append(d =>
        d.Query<(long Project, long Connection, string Kind)>(@"SELECT DISTINCT s.project_id, s.connection_id, k.kind FROM standing_tools s JOIN connections k ON k.id=s.connection_id
                WHERE k.removed_at IS NULL AND NOT EXISTS (SELECT 1 FROM standing_tools w WHERE w.project_id=s.project_id AND w.connection_id=s.connection_id AND w.resource=@wide)
                ORDER BY s.project_id, s.connection_id", new { wide = Resource.AccountWideId })
            .Where(x => kinds.Find(x.Kind) is IToolKind { AccountWide: not null })
            .Select(x => Added(x.Project, x.Connection, Resource.AccountWide, false, null)).ToArray());

    public static NewEvent WritesChanged(long project, long connection, string resource, bool writes, long? by) =>
        new($"project-{project}", "ProjectToolWritesChanged", new { projectId = project, connectionId = connection, resource, writes }, by);

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/projects/{id:long}/tools").RequireAuthorization();

        // the Tools card: the project's tools, what they are in the company's connections, and whether agents may write
        api.MapGet("", (long id, HttpContext ctx, Db db, ConnectionKinds kinds) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
            var company = Company(c);
            var live = ConnectionKinds.Live(c).ToDictionary(l => l.Id);
            return Results.Ok(new
            {
                canEdit = Access.CanEditProject(c, id, me), company,
                connections = live.Values.Count(l => kinds.Find(l.Kind) is IToolKind),
                tools = Of(c, id).Where(t => live.ContainsKey(t.ConnectionId)).Select(t =>
                {
                    var kind = kinds.Find(live[t.ConnectionId].Kind);
                    var wide = t.Resource == Resource.AccountWideId;
                    return new
                    {
                        connectionId = t.ConnectionId, resource = t.Resource, name = t.Name, key = t.ResourceKey, writes = t.Writes == 1,
                        kind = kind?.Id, kindName = kind?.Name, noun = wide ? null : kind?.ResourceNoun.One, through = $"{Possessive(company)} {kind?.Name}",
                        accountWide = wide, says = wide ? (kind as IToolKind)?.AccountWide : null,
                    };
                }),
            });
        });

        // Add from the company's connections: what the company's tool connections reach, for a lead to pick from (a query: no events)
        api.MapGet("/available", async (long id, HttpContext ctx, Db db, ConnectionKinds kinds, ConnectionReach reach) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
            if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads or an admin can add a tool.");
            var have = Of(c, id).Select(t => (t.ConnectionId, t.Resource)).ToHashSet();
            var list = new List<object>(); var errors = new List<string>();
            foreach (var con in ConnectionKinds.Live(c))
            {
                if (kinds.Find(con.Kind) is not IToolKind kind) continue;
                var (resources, error) = await reach.Get(c, kind, con, ctx.RequestAborted);
                if (resources is null) { errors.Add($"{kind.Name} · {con.Account}: {error}"); continue; }
                list.AddRange(kind.WithAccountWide(resources).Select(r => new { connectionId = con.Id, resource = r.Id, name = r.Name, key = r.Key,
                    noun = r.IsAccountWide ? null : kind.ResourceNoun.One, accountWide = r.IsAccountWide, says = r.IsAccountWide ? kind.AccountWide : null,
                    connection = $"{kind.Name} · {con.Account}", kindName = kind.Name, inProject = have.Contains((con.Id, r.Id)) }));
            }
            return Results.Ok(new { tools = list, errors });
        });

        api.MapPost("", async (long id, ProjectToolBody b, HttpContext ctx, Db db, IEventStore store, ConnectionKinds kinds, ConnectionReach reach, Realtime rt) =>
        {
            var me = Me(ctx);
            Resource? found;
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
                if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads or an admin can add a tool.");
                if (ConnectionKinds.Get(c, b.ConnectionId) is not { RemovedAt: null } con || kinds.Find(con.Kind) is not IToolKind kind) return Err(404, "There's no such tool connection.");
                var (resources, error) = await reach.Get(c, kind, con, ctx.RequestAborted);
                if (resources is null) return Err(502, $"CoWork couldn't ask {kind.Name} what it reaches: {error}");
                found = kind.WithAccountWide(resources).FirstOrDefault(r => r.Id == b.Resource);
                if (found is null) return Err(404, $"{kind.Name} · {con.Account} doesn't reach that {kind.ResourceNoun.One}.");
            }
            store.Append(d => d.Scalar<int>("SELECT COUNT(*) FROM standing_tools WHERE project_id=@id AND connection_id=@c AND resource=@r", new { id, c = b.ConnectionId, r = found.Id }) > 0
                ? Array.Empty<NewEvent>() : new[] { Added(id, b.ConnectionId, found, false, me) });
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });

        // "Agents may write": on, agents write to it as CoWork without asking; off, a write is an ask to whoever answers for the agent
        api.MapPut("/{connectionId:long}/{resource}/writes", async (long id, long connectionId, string resource, ProjectToolWritesBody b, HttpContext ctx, Db db, IEventStore store, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
                if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads or an admin can change that.");
            }
            // decided 15 December 2026: writes to what names no team always ask
            if (resource == Resource.AccountWideId && b.Writes) return Err(400, "Writes to account-wide always ask, so agents can't be let write there.");
            var found = true;
            store.Append(d =>
            {
                var now = d.Scalar<long?>("SELECT writes FROM standing_tools WHERE project_id=@id AND connection_id=@connectionId AND resource=@resource", new { id, connectionId, resource });
                found = now is not null;
                return now is null || now == (b.Writes ? 1 : 0) ? Array.Empty<NewEvent>() : new[] { WritesChanged(id, connectionId, resource, b.Writes, me) };
            });
            if (!found) return Err(404, "That isn't one of the project's tools.");
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });

        api.MapDelete("/{connectionId:long}/{resource}", async (long id, long connectionId, string resource, HttpContext ctx, Db db, IEventStore store, Realtime rt) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, id, me)) return Err(404, "No such project.");
                if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads or an admin can remove a tool.");
            }
            var found = true;
            store.Append(d =>
            {
                var name = d.Scalar<string?>("SELECT name FROM standing_tools WHERE project_id=@id AND connection_id=@connectionId AND resource=@resource", new { id, connectionId, resource });
                found = name is not null;
                return name is null ? Array.Empty<NewEvent>()
                    : new[] { new NewEvent($"project-{id}", "ProjectToolRemoved", new { projectId = id, connectionId, resource, name }, me) };
            });
            if (!found) return Err(404, "That isn't one of the project's tools.");
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });
    }
}
