using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record MemoryBody(string? Layer, long? OwnerId, string? Text);
public record MemorySharedBody(bool Shared);
public record MemorySettingsBody(string? Learn);
public record MemoryMoveBody(string? Layer, long? OwnerId);
public record MemoryServerKnobs(string? Mode, string[]? LayersOff, int? Budget, string? Lifetime);
public record MemoryProjectKnobs(string? Saves, string? Edit);
public record MemoryAgentKnobs(string[]? StartsOff, bool? MaySave);

/// <summary>
/// The memory pages and a thread's "What it started with" (Agents; memory, slices 1 to 4). Privacy is the cornerstone: every route checks who
/// may see the layer, and a layer (or a memory in it) the caller may not see answers 404, never 403, since whether it exists is not theirs to know.
/// Lumen Labs' memory (the server's) is seen by everyone, and only admins add, keep, edit or forget one; what waits for them (suggestions) only
/// they see. Anyone else's Move into it suggests it.
/// A project's memory is seen by whoever sees the project, and anyone in it may edit or forget a memory; leads and admins add one. An agent's own
/// memory is seen by whoever sees the agent (in Settings: its owner, admins, the people of projects it's enabled in), and only whoever answers
/// for it (its owner, an admin) adds, edits or forgets one. A person's own memory (Memory › Yours) is seen, changed and exported by them alone:
/// admins included, anyone else gets 404, no list or count names it, and "What it started with" never shows or counts it to anyone else.
/// A channel's own memory (a private channel's, a group message's) is seen, edited and forgotten only by the people who may see that channel now:
/// someone who left it gets 404 like anyone else, and it is never added to from the page (only what agents learn there goes in).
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
            // yours first, and only yours: nobody else's own memory is listed, or counted, to anyone
            var yours = Access.IsActivePerson(c, me) ? [Summary(c, MemoryRules.Person, me, "Yours", me)] : Array.Empty<object>();
            // the server's, last: everyone sees it
            var server = Access.IsActivePerson(c, me) ? [Summary(c, MemoryRules.Server, 0, ServerName(c), me)] : Array.Empty<object>();
            // a private channel's or a group message's memory: a tab for each one the person is in that has memories
            var channels = c.Query<long>("SELECT DISTINCT owner_id FROM memories WHERE layer=@layer AND state='kept'", new { layer = MemoryRules.Channel })
                .Where(ch => Sees(c, MemoryRules.Channel, ch, me))
                .Select(ch => (Id: ch, Name: MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), MemoryRules.Channel, ch) ?? ""))
                .Select(ch => (ch, Summary: Summary(c, MemoryRules.Channel, ch.Id, ch.Name, me))).Where(x => MemoryCommands.Layer(c, MemoryRules.Channel, x.ch.Id).Count > 0)
                .OrderBy(x => x.ch.Name, StringComparer.OrdinalIgnoreCase).Select(x => x.Summary);
            // a layer the server turned off isn't listed (it's empty: turning it off forgot it), nor is anything while memory is off
            var policy = MemoryPolicy.ForServer(c);
            IEnumerable<object> If(string layer, IEnumerable<object> list) => policy.Mode != MemoryPolicy.Off && !policy.LayersOff.Contains(layer) ? list : [];
            var listed = If(MemoryRules.Person, yours).Concat(If(MemoryRules.Project, projects)).Concat(If(MemoryRules.Channel, channels))
                .Concat(If(MemoryRules.Agent, agents)).Concat(If(MemoryRules.Server, server));
            return Results.Ok(new { layers = listed, budget = policy.Budget, mode = policy.Mode,
                cap = new { server = MemoryRules.ServerCap, project = MemoryRules.ProjectCap, channel = MemoryRules.ChannelCap, agent = MemoryRules.AgentCap, person = MemoryRules.PersonCap } });
        });

        g.MapGet("/memory/{layer}/{ownerId:long}", (string layer, long ownerId, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Sees(c, layer, ownerId, me)) return NoSuchLayer;
            var name = layer == MemoryRules.Person ? "Yours" : MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), layer, ownerId)!;
            var list = MemoryCommands.Layer(c, layer, ownerId);
            if (layer == MemoryRules.Person) return Results.Ok(Yours(c, me, name, list));
            // what waits to be kept: only to whoever may keep it
            var waiting = CanKeep(c, layer, ownerId, me)
                ? c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@ownerId AND state='suggested' ORDER BY created_at DESC", new { layer, ownerId }).ToList() : [];
            return Results.Ok(new
            {
                summary = Summary(c, layer, ownerId, name, me),
                memories = list.OrderBy(m => m.Memory.Kind == MemoryRules.Told ? 0 : 1).ThenByDescending(m => m.Memory.CreatedAt).Select(m => Dto(c, m.Memory, m.DaysLeft, me)),
                waiting = waiting.Select(m => new { memory = Dto(c, m, null, me), takesThePlaceOf = TakesThePlaceOf(c, m, me), learnedInTwoProjects = m.SavedBy == 0 }),
            });
        });

        // a person tells a layer something: a project's leads and admins, an agent's owner or an admin
        g.MapPost("/memory", (MemoryBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            if (b.Layer is not (MemoryRules.Server or MemoryRules.Project or MemoryRules.Agent or MemoryRules.Person) || b.OwnerId is not { } ownerId) return Err(400, "Say which memory: yours, a project's, an agent's or the server's.");
            using (var c = db.Open())
            {
                if (!Sees(c, b.Layer, ownerId, me)) return NoSuchLayer;
                if (!CanAdd(c, b.Layer, ownerId, me))
                    return Err(403, b.Layer switch
                    {
                        MemoryRules.Server => $"Only admins add to {MemoryCommands.LayerName(MemoryRules.Server, ServerName(c))}.",
                        MemoryRules.Project => "Only the project's leads and admins add to its memory.",
                        _ => "Only whoever answers for the agent adds to its memory.",
                    });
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

        // Move: where a memory may go, and moving it there. Only to a layer whose people may all see where it was learned (MemoryCommands.MayMove),
        // so nothing moves out of a private channel or a group message into its project. A layer the caller may not see answers 404.
        g.MapGet("/memory/{id}/moves", (string id, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            var m = MemoryCommands.Find(c, id);
            if (m is null || !SeesMemory(c, m, me)) return NoSuchLayer;
            return Results.Ok(new { moves = Moves(c, m, me) });
        });
        g.MapPost("/memory/{id}/move", (string id, MemoryMoveBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            if (b.Layer is not { } layer || b.OwnerId is not { } owner) return Err(400, "Say where to move it.");
            bool suggest;
            using (var c = db.Open())
            {
                var m = MemoryCommands.Find(c, id);
                if (m is null || !SeesMemory(c, m, me) || !Sees(c, layer, owner, me)) return NoSuchLayer;
                if (!CanChange(c, m.Layer, m.OwnerId, me) || !CanMoveInto(c, layer, owner, me))
                    return Err(403, layer == MemoryRules.Project ? "Only the project's leads and admins move a memory into its memory." : "You may not move this memory there.");
                // into Lumen Labs' memory: an admin moves it; anyone else suggests it, and it waits for an admin
                suggest = layer == MemoryRules.Server && !Access.IsAdmin(c, me);
            }
            if (suggest)
            {
                var r = Change(id, me, db, m => MemoryCommands.SuggestForServer(store, m, me));
                return r is IStatusCodeHttpResult { StatusCode: 200 } ? Results.Ok(new { ok = true, suggested = true }) : r;
            }
            return Change(id, me, db, m => MemoryCommands.Move(store, m, layer, owner, me));
        });
        // keep what waited: a lesson about you, by you; a suggestion for Lumen Labs, by an admin; a project agent's lesson, by its leads
        g.MapPost("/memory/{id}/keep", (string id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            MemoryRow? m;
            using (var c = db.Open())
            {
                m = MemoryCommands.Find(c, id);
                if (m is null || !SeesMemory(c, m, me)) return NoSuchLayer;
                if (!CanKeep(c, m.Layer, m.OwnerId, me)) return Err(403, m.Layer == MemoryRules.Project ? "Only the project's leads keep what its agents suggest." : "You may not keep this memory.");
            }
            return MemoryCommands.Keep(store, m, me) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
        });
        // your own memory: mark one fine in shared threads, your switch, export, forget everything
        g.MapPut("/memory/{id}/shared", (string id, MemorySharedBody b, HttpContext ctx, Db db, IEventStore store) =>
            Change(id, Me(ctx), db, m => MemoryCommands.MarkShared(store, m, b.Shared, Me(ctx))));
        g.MapPut("/memory/settings", (MemorySettingsBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsActivePerson(c, me)) return NoSuchLayer;
            return MemoryCommands.SetLearn(store, me, b.Learn ?? "") is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
        });
        g.MapGet("/me/memory/export", (HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.IsActivePerson(c, me)) return NoSuchLayer;
            var rows = c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@me AND state IN ('kept','suggested') ORDER BY created_at", new { layer = MemoryRules.Person, me });
            var export = new
            {
                exportedAt = DateTimeOffset.UtcNow, person = c.ExecuteScalar<string>("SELECT display_name FROM members WHERE id=@me", new { me }),
                whatAgentsLearnAboutYou = MemoryCommands.Learn((sql, a) => c.ExecuteScalar<string?>(sql, a), me),
                memories = rows.Select(m => new
                {
                    id = m.Id, kind = m.Kind, text = m.Text, how = m.How, waiting = m.State == "suggested", fineInSharedThreads = m.Shared,
                    savedAt = DateTimeOffset.FromUnixTimeMilliseconds(m.CreatedAt), learnedIn = Sources(c, m.Id, me),
                }),
            };
            ctx.Response.Headers.ContentDisposition = "attachment; filename=\"my-memory.json\"";
            return Results.Json(export, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        });
        g.MapDelete("/me/memory", (HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsActivePerson(c, me)) return NoSuchLayer;
            return Results.Ok(new { forgotten = MemoryCommands.ForgetEverything(store, me, me) });
        });

        // the cards of your own memory's saves in a thread: shown only to you, so nobody else learns a save happened
        g.MapGet("/threads/{id:long}/memory/yours", (long id, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
            if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
            var saves = c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@me AND thread_id=@id ORDER BY created_at", new { layer = MemoryRules.Person, me, id });
            return Results.Ok(new
            {
                cards = saves.Select(m => new
                {
                    id = m.Id, agentId = m.SavedBy, kind = m.Kind, text = m.Text, how = m.How, state = m.State, shared = m.Shared, createdAt = m.CreatedAt,
                    toldBy = m.ToldBy, direct = c.ExecuteScalar<string>("SELECT kind FROM channels WHERE id=@channel", new { channel }) == "direct",
                }),
            });
        });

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
            // what of the caller's own memory each agent started with: theirs alone, from their own stream; nobody else's is ever read here
            var mine = c.Query<(long AgentId, string Ids, int Tokens, int LeftOut, long LoadedAt)>(
                "SELECT agent_id, ids, tokens, left_out, loaded_at FROM memory_person_loads WHERE thread_id=@id AND person_id=@me", new { id, me }).ToDictionary(x => x.AgentId);
            var direct = c.ExecuteScalar<string>("SELECT kind FROM channels WHERE id=@channel", new { channel }) == "direct";
            return Results.Ok(new
            {
                budget = MemoryPolicy.ForServer(c).Budget,
                agents = agents.Select(a =>
                {
                    // the shared layers' (a person's own never goes in the thread's record; skipped here all the same)
                    var ids = a.Ids is null ? [] : JsonSerializer.Deserialize<string[]>(a.Ids) ?? [];
                    var rows = c.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @ids AND layer<>@person", new { ids, person = MemoryRules.Person }).ToDictionary(m => m.Id);
                    var kept = ids.Where(i => rows.TryGetValue(i, out var m) && m.State == "kept").Select(i => rows[i]).ToList();
                    var yours = mine.TryGetValue(a.AgentId, out var y) ? JsonSerializer.Deserialize<string[]>(y.Ids) ?? [] : [];
                    var yourRows = c.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @yours AND layer=@person AND owner_id=@me", new { yours, person = MemoryRules.Person, me }).ToDictionary(m => m.Id);
                    var yourKept = yours.Where(i => yourRows.TryGetValue(i, out var m) && m.State == "kept").Select(i => yourRows[i]).ToList();
                    return new
                    {
                        agentId = a.AgentId, handle = a.Handle, started = a.LoadedAt is not null || y.LoadedAt != 0, loadedAt = a.LoadedAt ?? (y.LoadedAt != 0 ? y.LoadedAt : null),
                        tokens = a.Tokens ?? 0, leftOut = a.LeftOut ?? 0, forgottenSince = ids.Length - kept.Count,
                        memories = kept.Select(m => new
                        {
                            layer = m.Layer, ownerId = m.OwnerId, layerName = MemoryCommands.OwnerName((sql, x) => c.ExecuteScalar<string?>(sql, x), m.Layer, m.OwnerId),
                            memory = Dto(c, m, null, me),
                        }),
                        // only the caller's own, and only to them: how many of theirs, never anyone else's
                        yours = new
                        {
                            tokens = y.Tokens, leftOut = y.LeftOut, forgottenSince = yours.Length - yourKept.Count,
                            alone = direct,
                            memories = yourKept.Select(m => Dto(c, m, null, me)),
                        },
                    };
                }),
            });
        });

        // the knobs (MemoryPolicy; step 13 of the prototype). Anyone may read the server's (Settings shows them, "you can see these, not change
        // them"); they are only the knobs: no memory, no count, nobody's layer. A project's for whoever sees it; an agent's for whoever sees it.
        g.MapGet("/memory-settings/server", (HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.IsActivePerson(c, me)) return NoSuchLayer;
            var p = MemoryPolicy.ForServer(c);
            return Results.Ok(new { mode = p.Mode, layersOff = p.LayersOff, budget = p.Budget, lifetime = p.Lifetime, canChange = Access.IsAdmin(c, me) });
        });
        g.MapPut("/memory-settings/server", (MemoryServerKnobs b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins change memory's server settings.");
            return MemoryPolicy.SetServer(store, me, b.Mode, b.LayersOff, b.Budget, b.Lifetime) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
        });
        g.MapGet("/memory-settings/projects/{id:long}", (long id, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!Access.CanSeeProject(c, id, me)) return NoSuchLayer;
            var p = MemoryPolicy.ForProject(c, id);
            return Results.Ok(new { projectId = id, name = c.ExecuteScalar<string>("SELECT name FROM projects WHERE id=@id", new { id }), saves = p.Saves, edit = p.Edit, canChange = Access.CanEditProject(c, id, me) });
        });
        g.MapPut("/memory-settings/projects/{id:long}", (long id, MemoryProjectKnobs b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, id, me)) return NoSuchLayer;
                if (!Access.CanEditProject(c, id, me)) return Err(403, "Only the project's leads change its memory settings.");
            }
            return MemoryPolicy.SetProject(store, me, id, b.Saves, b.Edit) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
        });
        g.MapGet("/memory-settings/agents/{id:long}", (long id, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (!SeesAgent(c, id, me)) return NoSuchLayer;
            var a = MemoryPolicy.ForAgent(c, id);
            return Results.Ok(new { agentId = id, handle = c.ExecuteScalar<string>("SELECT handle FROM members WHERE id=@id", new { id }), startsOff = a.StartsOff, maySave = a.MaySave,
                team = c.ExecuteScalar<long?>("SELECT owner_id FROM agents WHERE member_id=@id", new { id }) is null, canChange = Api.CanAdminAgent(c, id, me) });
        });
        g.MapPut("/memory-settings/agents/{id:long}", (long id, MemoryAgentKnobs b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (!SeesAgent(c, id, me)) return NoSuchLayer;
                if (!Api.CanAdminAgent(c, id, me)) return Err(403, "Only whoever answers for the agent changes its memory settings.");
            }
            return MemoryPolicy.SetAgent(store, me, id, b.StartsOff, b.MaySave) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
        });

        // the memory pages and the save cards follow changes: only people who may see the layer hear that it changed
        var rt = app.Services.GetRequiredService<Realtime>();
        app.Services.GetRequiredService<IEventStore>().Subscribe(batch =>
        {
            var changed = batch.Where(e => e.StreamId.StartsWith("memory-", StringComparison.Ordinal))
                .SelectMany(e => e.Str("toLayer") is { } to ? new[] { (Layer: e.Str("layer") ?? "", OwnerId: e.LongOrNull("ownerId") ?? 0), (Layer: to, OwnerId: e.Long("toOwnerId")) }
                    : [(Layer: e.Str("layer") ?? "", OwnerId: e.LongOrNull("ownerId") ?? 0)]).Distinct().ToList();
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
            if (m is null || !SeesMemory(c, m, me)) return NoSuchLayer;
            if (!CanChange(c, m.Layer, m.OwnerId, me))
                return Err(403, m.Layer == MemoryRules.Server ? "Only admins change the server's memory." : "Only whoever answers for the agent changes its memory.");
        }
        return change(m) is { } problem ? Err(400, problem) : Results.Ok(new { ok = true });
    }

    /// <summary>Whether the person may see a layer at all; everything else about it answers 404 when they may not.</summary>
    public static bool Sees(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        // the server's: everyone who hasn't left
        MemoryRules.Server => ownerId == 0 && Access.IsActivePerson(c, me),
        MemoryRules.Project => Access.CanSeeProject(c, ownerId, me),
        MemoryRules.Agent => SeesAgent(c, ownerId, me),
        // a person's own memory: them alone. Not admins, not leads, not an agent's owner
        MemoryRules.Person => ownerId == me && Access.IsActivePerson(c, me),
        // a channel's own memory: whoever may see the channel now (a private channel's or a group message's people; admins only if they're in it)
        MemoryRules.Channel => Access.IsActivePerson(c, me) && Access.CanSee(c, ownerId, me),
        _ => false,
    };

    /// <summary>Whether the person may see this memory: its layer, and for a suggestion for Lumen Labs, only admins (who keep what goes in).</summary>
    static bool SeesMemory(SqliteConnection c, MemoryRow m, long me) =>
        Sees(c, m.Layer, m.OwnerId, me) && (m.Layer != MemoryRules.Server || m.State != "suggested" || Access.IsAdmin(c, me));

    static string ServerName(SqliteConnection c) => MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), MemoryRules.Server, 0) ?? "";

    /// <summary>Who keeps what waits in a layer: the person their own; admins Lumen Labs'; a project's leads and admins its agents' lessons.</summary>
    static bool CanKeep(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        MemoryRules.Person => Sees(c, layer, ownerId, me),
        MemoryRules.Server => Access.IsAdmin(c, me),
        MemoryRules.Project => Access.CanEditProject(c, ownerId, me),
        _ => false,
    };

    /// <summary>What a suggestion takes the place of once kept, as the caller may see it: the project memories a lesson learned in two projects came
    /// from (admins see every project's). A person's own memory it came from is never named: only its owner sees that.</summary>
    static List<object> TakesThePlaceOf(SqliteConnection c, MemoryRow m, long me)
    {
        var list = m.TakesThePlaceOf();
        return c.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @list", new { list }).Where(x => x.Layer != MemoryRules.Person && Sees(c, x.Layer, x.OwnerId, me))
            .Select(x => (object)new
            {
                id = x.Id, layer = x.Layer, ownerId = x.OwnerId, name = MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), x.Layer, x.OwnerId),
                text = x.Text, state = x.State, createdAt = x.CreatedAt, savedBy = c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@id", new { id = x.SavedBy }),
            }).ToList();
    }

    /// <summary>The agents someone sees, as in Settings: admins all of them, the owner theirs, anyone the agents enabled in their projects.</summary>
    static bool SeesAgent(SqliteConnection c, long agentId, long me) =>
        Access.IsActivePerson(c, me) && c.ExecuteScalar<int>("SELECT COUNT(*) FROM members WHERE id=@agentId AND kind='agent' AND removed=0", new { agentId }) > 0
        && (Api.CanAdminAgent(c, agentId, me) || c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM project_agents pa JOIN project_members pm ON pm.project_id=pa.project_id
            WHERE pa.agent_id=@agentId AND pm.member_id=@me", new { agentId, me }) > 0);

    static bool CanAdd(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        MemoryRules.Server => Access.IsAdmin(c, me),
        MemoryRules.Project => Access.CanEditProject(c, ownerId, me),
        MemoryRules.Person => Sees(c, layer, ownerId, me),
        MemoryRules.Channel => false,
        _ => Api.CanAdminAgent(c, ownerId, me),
    };

    /// <summary>Who may move a memory into a layer: a project's leads and admins (as for adding to it), anyone who sees a channel, a person into
    /// their own memory only, anyone into Lumen Labs' (an admin moves it; anyone else's becomes a suggestion that waits for an admin).</summary>
    static bool CanMoveInto(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        MemoryRules.Server => Sees(c, layer, ownerId, me),
        MemoryRules.Project => Access.CanEditProject(c, ownerId, me),
        MemoryRules.Channel => Sees(c, layer, ownerId, me),
        MemoryRules.Person => ownerId == me && Sees(c, layer, ownerId, me),
        _ => false,
    };

    /// <summary>Where a memory may move, as its card and the memory page offer it, with whether it may and why not: a channel's memory, the
    /// project its channel is in; a person's own, the project it was learned in and Lumen Labs'; a project's, Lumen Labs'. Into Lumen Labs' memory,
    /// anyone but an admin only suggests (<c>suggest</c>).</summary>
    static List<object> Moves(SqliteConnection c, MemoryRow m, long me)
    {
        var moves = new List<object>();
        var read = new ReadContext(c);
        void Offer(string layer, long owner)
        {
            if (!Sees(c, layer, owner, me) || (layer == m.Layer && owner == m.OwnerId)) return;
            var why = MemoryCommands.MayMove(read, m, layer, owner)
                ?? (CanMoveInto(c, layer, owner, me) ? null : layer == MemoryRules.Project ? "Only the project's leads and admins move a memory into its memory." : "You may not move it there.");
            moves.Add(new
            {
                layer, ownerId = owner, name = MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), layer, owner), allowed = why is null, why,
                suggest = layer == MemoryRules.Server && !Access.IsAdmin(c, me),
            });
        }
        long? ProjectOfChannel(long? ch) => ch is { } x ? c.ExecuteScalar<long?>("SELECT project_id FROM channels WHERE id=@x", new { x }) : null;
        switch (m.Layer)
        {
            case MemoryRules.Channel:
                if (ProjectOfChannel(m.OwnerId) is { } project) Offer(MemoryRules.Project, project);
                break;
            case MemoryRules.Person:
                if (ProjectOfChannel(m.ChannelId) is { } learnedIn) Offer(MemoryRules.Project, learnedIn);
                Offer(MemoryRules.Server, 0);
                break;
            case MemoryRules.Project:
                Offer(MemoryRules.Server, 0);
                break;
        }
        return moves;
    }

    /// <summary>Anyone in the project edits or forgets a project memory (or only its leads, its knob); only whoever answers for an agent changes its
    /// own; only you change yours; only admins change the server's.</summary>
    static bool CanChange(SqliteConnection c, string layer, long ownerId, long me) => layer switch
    {
        MemoryRules.Server => Access.IsAdmin(c, me),
        MemoryRules.Project => MemoryPolicy.ForProject(c, ownerId).Edit == MemoryPolicy.Leads ? Access.CanEditProject(c, ownerId, me) : Access.CanSeeProject(c, ownerId, me),
        MemoryRules.Person or MemoryRules.Channel => Sees(c, layer, ownerId, me),
        _ => Api.CanAdminAgent(c, ownerId, me),
    };

    /// <summary>Memory › Yours: your memories (told and learned, with the switch for shared threads, where each was learned and last used), the
    /// lessons waiting for you, and your switch "What agents learn about you". Only ever built for the person themselves.</summary>
    static object Yours(SqliteConnection c, long me, string name, List<(MemoryRow Memory, int? DaysLeft)> kept)
    {
        var waiting = c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@me AND state='suggested' ORDER BY created_at DESC", new { layer = MemoryRules.Person, me }).ToList();
        // where each was last used: the latest harness session that started with it
        var loads = c.Query<(long ThreadId, string Ids, long LoadedAt)>("SELECT thread_id, ids, loaded_at FROM memory_person_loads WHERE person_id=@me ORDER BY loaded_at DESC", new { me }).ToList();
        object? LastUsed(string id)
        {
            foreach (var l in loads)
            {
                if (!(JsonSerializer.Deserialize<string[]>(l.Ids) ?? []).Contains(id)) continue;
                var ch = c.QueryFirstOrDefault<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@t", new { t = l.ThreadId });
                var sees = ch is not null && Access.CanSee(c, ch.Id, me);
                return new { threadId = sees ? l.ThreadId : (long?)null, channelId = sees ? ch!.Id : (long?)null, threadTitle = sees ? ThreadList.TitleFor(c, l.ThreadId) : null,
                    at = l.LoadedAt, alone = ch?.Kind == "direct" };
            }
            return null;
        }
        object Mine(MemoryRow m, int? daysLeft) => new { memory = Dto(c, m, daysLeft, me), shared = m.Shared, learnedIn = Sources(c, m.Id, me), lastUsed = LastUsed(m.Id), waiting = m.State == "suggested" };
        return new
        {
            summary = Summary(c, MemoryRules.Person, me, name, me),
            memories = kept.OrderBy(m => m.Memory.Kind == MemoryRules.Told ? 0 : 1).ThenByDescending(m => m.Memory.CreatedAt).Select(m => Mine(m.Memory, m.DaysLeft)),
            waiting = waiting.Select(m => Mine(m, null)),
            learn = MemoryCommands.Learn((sql, a) => c.ExecuteScalar<string?>(sql, a), me),
        };
    }

    /// <summary>The channels a person's memory was learned from, by name, as that person may see them now.</summary>
    static string[] Sources(SqliteConnection c, string memoryId, long me) =>
        c.Query<(long Id, string Name)>("SELECT ch.id, ch.name FROM memory_sources s JOIN channels ch ON ch.id=s.channel_id WHERE s.memory_id=@memoryId ORDER BY ch.name", new { memoryId })
            .Where(ch => Access.CanSee(c, ch.Id, me)).Select(ch => "#" + ch.Name).ToArray();

    static object Summary(SqliteConnection c, string layer, long ownerId, string name, long me)
    {
        var kept = MemoryCommands.Layer(c, layer, ownerId);
        return new
        {
            layer, ownerId, name, group = layer == MemoryRules.Channel && !name.StartsWith('#'), count = kept.Count, cap = MemoryRules.Cap(layer), tokens = kept.Sum(m => MemoryRules.Tokens(StartsWith.Line(m.Memory))),
            canAdd = CanAdd(c, layer, ownerId, me), canChange = CanChange(c, layer, ownerId, me), canKeep = CanKeep(c, layer, ownerId, me),
            // a project's knob for its agents' memories: now, suggest or off, so the page says how they're kept
            saves = layer == MemoryRules.Project ? MemoryPolicy.ForProject(c, ownerId).Saves : null,
        };
    }

    /// <summary>A memory as the pages show it. Where it was learned is named only to someone who may see that thread.</summary>
    static object Dto(SqliteConnection c, MemoryRow m, int? daysLeft, long me)
    {
        string? Name(long? id) => id is { } x ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@x", new { x }) : null;
        var seesThread = m.ThreadId is { } t && m.ChannelId is { } ch && Access.CanSee(c, ch, me);
        return new
        {
            id = m.Id, layer = m.Layer, ownerId = m.OwnerId, kind = m.Kind, text = m.Text, how = m.How, createdAt = m.CreatedAt, state = m.State,
            savedBy = new { id = m.SavedBy, name = Name(m.SavedBy) }, toldBy = m.ToldBy is { } told ? new { id = told, name = Name(told) } : null,
            threadId = seesThread ? m.ThreadId : null, channelId = seesThread ? m.ChannelId : null, threadTitle = seesThread ? ThreadList.TitleFor(c, m.ThreadId!.Value) : null,
            lifetime = m.Lifetime, daysLeft = daysLeft is { } d ? Math.Max(0, d) : (int?)null, relearned = m.Relearned, uses = m.Uses,
        };
    }
}
