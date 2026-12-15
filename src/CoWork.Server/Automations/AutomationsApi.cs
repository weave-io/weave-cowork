using System.Security.Claims;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Automations' routes: a project's automations, which everyone in the project reads and only its leads change (Save, Turn on, Turn off), and
/// the bootstrap's automations (the authors of what they post, the channels they watch, the agents they give work to).
/// </summary>
public static class AutomationsApi
{
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static long Me(HttpContext ctx) => long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    const long Week = 7L * 24 * 60 * 60 * 1000;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/projects/{projectId:long}/automations").RequireAuthorization();
        g.MapGet("", (long projectId, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            return Results.Ok(new
            {
                canManage = Access.IsLead(c, projectId, me),
                leads = Leads(c, projectId),
                automations = Automations.InProject(c, projectId).Select(a => View(c, a)).ToList(),
            });
        });
        g.MapGet("/{id:long}", (long projectId, long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me) || Automations.Find(c, id) is not { } a || a.ProjectId != projectId) return Err(404, "No such automation.");
            return Results.Ok(new { canManage = Access.IsLead(c, projectId, me), leads = Leads(c, projectId), automation = View(c, a), runs = Runs(c, a) });
        });
        g.MapPost("", (long projectId, AutomationBody b, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.Save(projectId, null, b, me)));
        g.MapPut("/{id:long}", (long projectId, long id, AutomationBody b, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.Save(projectId, id, b, me)));
        g.MapPost("/{id:long}/on", (long projectId, long id, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.TurnOn(projectId, id, me)));
        g.MapPost("/{id:long}/off", (long projectId, long id, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.TurnOff(projectId, id, me)));
    }

    static async Task<IResult> Command(HttpContext ctx, Realtime rt, Func<long, Automations.Outcome> command)
    {
        var done = command(Me(ctx));
        if (done.Refused is not null) return Err(done.Status, done.Refused);
        await rt.ToAll("bootstrap-changed");             // its name as an author, the channel it watches and the project's list change for everyone
        return Results.Ok(new { id = done.Id });
    }

    static List<string> Leads(SqliteConnection c, long projectId) =>
        c.Query<string>("SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@projectId AND pm.role='lead' AND m.removed=0 ORDER BY pm.rowid", new { projectId }).ToList();

    static string? Name(SqliteConnection c, long? id) => id is { } m ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@m", new { m }) : null;

    /// <summary>An automation as its project's list and the builder show it: what it watches and does (with the names a sentence needs), who
    /// answers, who made it, and its runs this week.</summary>
    static object View(SqliteConnection c, AutomationRow a)
    {
        var def = a.Parsed;
        var since = Db.Now() - Week;
        return new
        {
            id = a.Id, name = a.Name, state = a.State, version = a.Version,
            trigger = new
            {
                kind = def.Trigger.Kind, channelId = def.Trigger.ChannelId, channel = Q.Channel(c, def.Trigger.ChannelId)?.Name,
                author = new { kind = def.Trigger.Author, id = def.Trigger.AuthorId, name = Name(c, def.Trigger.AuthorId) },
                contains = def.Trigger.Contains, notAReply = def.Trigger.NotAReply,
            },
            steps = def.Steps.Select(s => new { kind = s.Kind, agentId = s.AgentId, agent = c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@a", new { a = s.AgentId }), instruction = s.Instruction }),
            whoAnswers = new { kind = def.WhoAnswers.Kind, personId = def.WhoAnswers.PersonId, name = Name(c, def.WhoAnswers.PersonId) },
            madeBy = a.MadeBy, madeByName = Name(c, a.MadeBy), savedAt = a.SavedAt,
            runsThisWeek = c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND started_at>=@since", new { id = a.Id, since }),
            lastRunAt = c.ExecuteScalar<long?>("SELECT MAX(started_at) FROM automation_runs WHERE automation_id=@id", new { id = a.Id }),
            failedRuns = c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND state='failed' AND started_at>=@since", new { id = a.Id, since }),
        };
    }

    /// <summary>Its latest runs, newest first: what started each, where it works, who answers, how it stands.</summary>
    static IEnumerable<object> Runs(SqliteConnection c, AutomationRow a) =>
        c.Query<RunRow>("SELECT * FROM automation_runs WHERE automation_id=@id ORDER BY n DESC LIMIT 50", new { id = a.Id }).Select(r => new
        {
            n = r.N, version = r.Version, state = r.State, postId = r.PostId, threadId = r.ThreadId, forId = r.ForId, forName = Name(c, r.ForId), answers = r.Answers,
            startedAt = r.StartedAt, endedAt = r.EndedAt, why = r.Why,
        }).ToList();

    /// <summary>The bootstrap's automations: those of projects the caller can see (their posts need an author's name; a channel says what
    /// watches it). Never their instructions.</summary>
    public static object Bootstrap(SqliteConnection c, long me) =>
        c.Query<AutomationRow>(Automations.Select + " ORDER BY name COLLATE NOCASE").Where(a => Access.CanSeeProject(c, a.ProjectId, me)).Select(a => new
        {
            id = a.Id, name = a.Name, projectId = a.ProjectId, state = a.State, channelId = a.ChannelId,
            agentIds = a.Parsed.Steps.Where(s => s.AgentId is not null).Select(s => s.AgentId!.Value).Distinct().ToList(),
        }).ToList();
}
