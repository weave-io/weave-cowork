using System.Security.Claims;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record LibraryBody(bool? On, long? HolderId);

/// <summary>
/// Library's routes (its contract with the web app; docs/build/library.md, slice 2): a project's library, which anyone in the project reads,
/// and which only its leads turn on or off or give the librarian role in (Project settings › Library).
/// </summary>
public static class LibraryApi
{
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static long Me(HttpContext ctx) => long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/projects/{projectId:long}/library").RequireAuthorization();
        g.MapGet("", (long projectId, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            return Results.Ok(Db.Snapshot(c, () => View(c, projectId, me)));
        });
        g.MapPut("", async (long projectId, LibraryBody b, HttpContext ctx, Db db, Realtime rt, IEventStore store) =>
        {
            var me = Me(ctx);
            string project;
            Dictionary<long, string> handles;
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
                if (!Access.IsLead(c, projectId, me)) return Err(403, "Only the project's leads can change its library.");
                if (b.HolderId is { } h && Q.Member(c, h) is not { Kind: "agent", Removed: false }) return Err(404, "No such agent.");
                project = Projects.Get(c, projectId)!.Name;
                handles = b.HolderId is { } holder ? new() { [holder] = Q.Member(c, holder)!.Handle } : new();
            }
            string? refused = null; var changed = false;
            store.Append(d =>
            {
                var (events, why) = Libraries.Decide(d, projectId, project, me, new LibraryChange(b.On, b.HolderId), id => handles.GetValueOrDefault(id, "it"));
                refused = why; changed = events.Count > 0;
                return events;
            });
            if (refused is not null) return Err(409, refused);
            if (changed) await rt.ToAll("bootstrap-changed");          // the librarian may have joined the project
            using var r = db.Open();
            return Results.Ok(View(r, projectId, me));
        });
    }

    /// <summary>What Project settings › Library shows: on or off, who holds the role (or that it is vacant, and why), who changed it last and
    /// when, who answers for the librarian (the project's leads), and who the role could go to.</summary>
    static object View(SqliteConnection c, long projectId, long me)
    {
        var library = Libraries.Of(c, projectId);
        var builtIn = Libraries.BuiltIn(c);
        object? Agent(long? id) => id is { } a && Q.Member(c, a) is { } m ? new { id = m.Id, handle = m.Handle, displayName = m.DisplayName, builtIn = a == builtIn } : null;
        string? NameOf(long? id) => id is { } m ? Q.Member(c, m)?.DisplayName : null;
        return new
        {
            on = library?.IsOn ?? false,
            holder = Agent(library?.HolderId),
            vacant = library is { HolderId: null, LeftId: { } left } ? new { handle = Q.Member(c, left)?.Handle, why = library.LeftWhy } : null,
            changedBy = NameOf(library?.ChangedBy), changedAt = library?.ChangedAt,
            canChange = Access.IsLead(c, projectId, me),
            leads = c.Query<string>(@"SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id
                WHERE pm.project_id=@projectId AND pm.role='lead' AND m.removed=0 ORDER BY pm.rowid", new { projectId }).ToList(),
            builtIn = Agent(builtIn),
            candidates = Libraries.Candidates(c, projectId).Select(id => Agent(id)).OfType<object>().ToList(),
        };
    }
}
