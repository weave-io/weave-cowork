using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record MemoryBody(string? Layer, long? OwnerId, string? Text);

/// <summary>
/// The memory pages and a thread's "What it started with" (Agents; memory, slice 1). Privacy is the cornerstone: every route checks who may
/// see the layer, and a layer (or a memory in it) the caller may not see answers 404, never 403, since whether it exists is not theirs to know.
/// A project's memory is seen by whoever sees the project, and anyone in it may edit or forget a memory; leads and admins add one. An agent's own
/// memory is seen by whoever sees the agent (in Settings: its owner, admins, the people of projects it's enabled in), and only whoever answers
/// for it (its owner, an admin) adds, edits or forgets one.
/// </summary>
public static class MemoryApi
{
    static long Me(HttpContext ctx) => long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static readonly IResult NoSuchLayer = Results.Json(new { error = "No such memory." }, statusCode: 404);

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api").RequireAuthorization();

        g.MapGet("/memory", (HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            var projects = c.Query<(long Id, string Name)>("SELECT id, name FROM projects ORDER BY name COLLATE NOCASE").Where(p => Access.CanSeeProject(c, p.Id, me))
                .Select(p => Summary(c, MemoryRules.Project, p.Id, p.Name, me));
            var agents = c.Query<(long Id, string Handle)>("SELECT m.id, m.handle FROM members m JOIN agents a ON a.member_id=m.id WHERE m.removed=0 ORDER BY m.handle")
                .Where(a => SeesAgent(c, a.Id, me)).Select(a => Summary(c, MemoryRules.Agent, a.Id, a.Handle, me));
            return Results.Ok(new { layers = projects.Concat(agents), cap = new { project = MemoryRules.ProjectCap, agent = MemoryRules.AgentCap }, budget = MemoryRules.Budget });
        });

        g.MapGet("/memory/{layer}/{ownerId:long}", (string layer, long ownerId, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Sees(c, layer, ownerId, me)) return NoSuchLayer;
            var name = MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), layer, ownerId)!;
            var list = MemoryCommands.Layer(c, layer, ownerId);
            return Results.Ok(new
            {
                summary = Summary(c, layer, ownerId, name, me),
                memories = list.OrderBy(m => m.Memory.Kind == MemoryRules.Told ? 0 : 1).ThenByDescending(m => m.Memory.CreatedAt).Select(m => Dto(c, m.Memory, m.DaysLeft, me)),
            });
        });

        // a person tells a layer something: a project's leads and admins, an agent's owner or an admin
        g.MapPost("/memory", (MemoryBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            if (b.Layer is not (MemoryRules.Project or MemoryRules.Agent) || b.OwnerId is not { } ownerId) return Err(400, "Say which memory: a project's or an agent's.");
            using (var c = db.Open())
            {
                if (!Sees(c, b.Layer, ownerId, me)) return NoSuchLayer;
                if (!CanAdd(c, b.Layer, ownerId, me))
                    return Err(403, b.Layer == MemoryRules.Project ? "Only the project's leads and admins add to its memory." : "Only whoever answers for the agent adds to its memory.");
            }
            var r = MemoryCommands.Remember(store, new Remember(b.Layer, ownerId, MemoryRules.Told, b.Text ?? "", null, me, me, me));
            if (r.Refused is { } why) return Err(400, why.Replace(" Nothing was saved.", "").Replace(" Use an id from the memories you started with.", ""));
            return Results.Ok(new { id = r.MemoryId, alreadyKnown = r.AlreadyKnown });
        });

        g.MapPut("/memory/{id}", (string id, MemoryBody b, HttpContext ctx, Db db, IEventStore store) =>
            Change(id, Me(ctx), db, m => MemoryCommands.Edit(store, m, b.Text ?? "", Me(ctx))));
        g.MapDelete("/memory/{id}", (string id, HttpContext ctx, Db db, IEventStore store) =>
            Change(id, Me(ctx), db, m => MemoryCommands.Forget(store, m, Me(ctx))));
        g.MapPost("/memory/{id}/undo", (string id, HttpContext ctx, Db db, IEventStore store) =>
            Change(id, Me(ctx), db, m => MemoryCommands.Undo(store, m, Me(ctx))));
        g.MapPost("/memory/{id}/restore", (string id, HttpContext ctx, Db db, IEventStore store) =>
            Change(id, Me(ctx), db, m => MemoryCommands.Restore(store, m, Me(ctx))));

        // What each agent in a thread started with: anyone who sees the thread sees it, since anyone there could ask the agent
        g.MapGet("/threads/{id:long}/memory", (long id, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
            if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
            var agents = c.Query<(long AgentId, string Handle, string? Ids, int? Tokens, int? LeftOut, long? LoadedAt)>(@"SELECT ta.agent_id, m.handle, l.ids, l.tokens, l.left_out, l.loaded_at
                FROM thread_agents ta JOIN members m ON m.id=ta.agent_id LEFT JOIN memory_loads l ON l.thread_id=ta.thread_id AND l.agent_id=ta.agent_id
                WHERE ta.thread_id=@id ORDER BY m.handle", new { id }).ToList();
            return Results.Ok(new
            {
                budget = MemoryRules.Budget,
                agents = agents.Select(a =>
                {
                    var ids = a.Ids is null ? [] : JsonSerializer.Deserialize<string[]>(a.Ids) ?? [];
                    var rows = c.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @ids", new { ids }).ToDictionary(m => m.Id);
                    var kept = ids.Where(i => rows.TryGetValue(i, out var m) && m.State == "kept").Select(i => rows[i]).ToList();
                    return new
                    {
                        agentId = a.AgentId, handle = a.Handle, started = a.LoadedAt is not null, loadedAt = a.LoadedAt, tokens = a.Tokens ?? 0, leftOut = a.LeftOut ?? 0,
                        forgottenSince = ids.Length - kept.Count,
                        memories = kept.Select(m => new
                        {
                            layer = m.Layer, ownerId = m.OwnerId, layerName = MemoryCommands.OwnerName((sql, x) => c.ExecuteScalar<string?>(sql, x), m.Layer, m.OwnerId),
                            memory = Dto(c, m, null, me),
                        }),
                    };
                }),
            });
        });

        // the memory pages and the save cards follow changes: only people who may see the layer hear that it changed
        var rt = app.Services.GetRequiredService<Realtime>();
        app.Services.GetRequiredService<IEventStore>().Subscribe(batch =>
        {
            var changed = batch.Where(e => e.StreamId.StartsWith("memory-", StringComparison.Ordinal))
                .Select(e => (Layer: e.Str("layer") ?? "", OwnerId: e.LongOrNull("ownerId") ?? 0)).Distinct().ToList();
            if (changed.Count == 0) return;
            var db = app.Services.GetRequiredService<Db>();
            _ = Task.Run(async () =>
            {
                foreach (var (layer, ownerId) in changed)
                {
                    List<long> people;
                    using (var c = db.Open())
                        people = c.Query<long>("SELECT p.member_id FROM people p JOIN members m ON m.id=p.member_id WHERE m.removed=0").Where(p => Sees(c, layer, ownerId, p)).ToList();
                    await rt.ToPeople(people, "memory-changed", new { layer, ownerId });
                }
            });
        });
    }

    static IResult Change(string id, long me, Db db, Func<MemoryRow, string?> change)
    {
        MemoryRow? m;
        using (var c = db.Open())
        {
            m = MemoryCommands.Find(c, id);
            if (m is null || !Sees(c, m.Layer, m.OwnerId, me)) return NoSuchLayer;
            if (!CanChange(c, m.Layer, m.OwnerId, me)) return Err(403, "Only whoever answers for the agent changes its memory.");
        }
        return change(m) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
    }

    /// <summary>Whether the person may see a layer at all; everything else about it answers 404 when they may not.</summary>
    public static bool Sees(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        MemoryRules.Project => Access.CanSeeProject(c, ownerId, me),
        MemoryRules.Agent => SeesAgent(c, ownerId, me),
        _ => false,
    };

    /// <summary>The agents someone sees, as in Settings: admins all of them, the owner theirs, anyone the agents enabled in their projects.</summary>
    static bool SeesAgent(SqliteConnection c, long agentId, long me) =>
        Access.IsActivePerson(c, me) && c.ExecuteScalar<int>("SELECT COUNT(*) FROM members WHERE id=@agentId AND kind='agent' AND removed=0", new { agentId }) > 0
        && (Api.CanAdminAgent(c, agentId, me) || c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM project_agents pa JOIN project_members pm ON pm.project_id=pa.project_id
            WHERE pa.agent_id=@agentId AND pm.member_id=@me", new { agentId, me }) > 0);

    static bool CanAdd(SqliteConnection c, string layer, long ownerId, long me) =>
        layer == MemoryRules.Project ? Access.CanEditProject(c, ownerId, me) : Api.CanAdminAgent(c, ownerId, me);

    /// <summary>Anyone in the project edits or forgets a project memory; only whoever answers for an agent changes its own.</summary>
    static bool CanChange(SqliteConnection c, string layer, long ownerId, long me) =>
        layer == MemoryRules.Project ? Access.CanSeeProject(c, ownerId, me) : Api.CanAdminAgent(c, ownerId, me);

    static object Summary(SqliteConnection c, string layer, long ownerId, string name, long me)
    {
        var kept = MemoryCommands.Layer(c, layer, ownerId);
        return new
        {
            layer, ownerId, name, count = kept.Count, cap = MemoryRules.Cap(layer), tokens = kept.Sum(m => MemoryRules.Tokens(StartsWith.Line(m.Memory))),
            canAdd = CanAdd(c, layer, ownerId, me), canChange = CanChange(c, layer, ownerId, me),
        };
    }

    /// <summary>A memory as the pages show it. Where it was learned is named only to someone who may see that thread.</summary>
    static object Dto(SqliteConnection c, MemoryRow m, int? daysLeft, long me)
    {
        string? Name(long? id) => id is { } x ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@x", new { x }) : null;
        var seesThread = m.ThreadId is { } t && m.ChannelId is { } ch && Access.CanSee(c, ch, me);
        return new
        {
            id = m.Id, layer = m.Layer, ownerId = m.OwnerId, kind = m.Kind, text = m.Text, how = m.How, createdAt = m.CreatedAt,
            savedBy = new { id = m.SavedBy, name = Name(m.SavedBy) }, toldBy = m.ToldBy is { } told ? new { id = told, name = Name(told) } : null,
            threadId = seesThread ? m.ThreadId : null, channelId = seesThread ? m.ChannelId : null, threadTitle = seesThread ? ThreadList.TitleFor(c, m.ThreadId!.Value) : null,
            lifetime = m.Lifetime, daysLeft = daysLeft is { } d ? Math.Max(0, d) : (int?)null, relearned = m.Relearned, uses = m.Uses,
        };
    }
}
