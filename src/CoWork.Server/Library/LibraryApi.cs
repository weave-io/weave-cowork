using System.Security.Claims;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record LibraryBody(bool? On, long? HolderId);
/// <summary>A correction of one fact: <c>text</c> (absent: keep it), <c>holdsFrom</c> (absent: keep it; null or "": no date), <c>remove</c>.</summary>
public record FactCorrectionBody(string FactId, string? Text, System.Text.Json.JsonElement? HoldsFrom, bool? Remove);
public record CorrectionBody(List<FactCorrectionBody>? Facts, List<string>? RemoveTopics);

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
        // the catalogue, as the Library screen reads it: a project's topics, and a topic's cards, only cards whose every source the reader sees
        g.MapGet("/topics", (long projectId, HttpContext ctx, Db db, TimeProvider time) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            // cards withdrawn in the last week, for the banner: only where the reader sees the source's channel
            var since = time.GetUtcNow().AddDays(-7).ToUnixTimeMilliseconds();
            return Results.Ok(Db.Snapshot(c, () => new { on = Libraries.Of(c, projectId)?.IsOn ?? false, topics = Catalogue.Topics(c, projectId, me), withdrawn = Catalogue.Withdrawals(c, projectId, me, since) }));
        });
        g.MapGet("/cards", (long projectId, string? topic, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            return Results.Ok(Db.Snapshot(c, () => new { topic, cards = Catalogue.Cards(c, me, projectId: projectId, topic: topic, limit: 200).Select(k => CardDto(c, k, me)).ToList() }));
        });
        // Correct card: a person who sees every source of the card changes a fact's words or date, or takes a fact or a topic off it
        g.MapPost("/cards/{cardId}/corrections", async (long projectId, string cardId, CorrectionBody b, HttpContext ctx, Db db, IEventStore store, Realtime rt, ProjectionRunner views) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
                if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            var change = new CardCorrection(
                (b.Facts ?? []).Select(f => new FactCorrection(f.FactId, f.Text, f.HoldsFrom is not null, f.HoldsFrom is { ValueKind: System.Text.Json.JsonValueKind.String } h ? h.GetString() : null, f.Remove == true)).ToList(),
                b.RemoveTopics ?? []);
            CorrectionDecision decision = new([]);
            var stored = store.Append(d => (decision = CardCorrections.Decide(d, projectId, cardId, me, change)).Events);
            if (decision.Refused is { } why) return Err(decision.Status, why);
            if (stored.Count > 0) await views.CatchUpAsync();         // the catalogue is async: the answer shows the corrected card
            using var r = db.Open();
            return Catalogue.Card(r, projectId, cardId, me) is { } card ? Results.Ok(CardDto(r, card, me)) : Err(404, "No such card.");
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

    /// <summary>A card as the Library screen shows it: its source (a link to the thread), topics, facts (flagged when possibly out of date), who
    /// drafted it, whether it's confirmed, who corrected it last, and whether the reader may correct it (a person who sees every source; the
    /// catalogue shows a card only to them, so a person reading it may).</summary>
    static object CardDto(SqliteConnection c, CatalogueCard k, long me) => new
    {
        id = k.Id, source = new { kind = k.Source.Kind, threadId = k.Source.ThreadId, channelId = k.Source.ChannelId, channelName = k.Source.ChannelName, title = k.Source.Title },
        topics = k.Topics, facts = k.Facts.Select(f => new { id = f.Id, text = f.Text, holdsFrom = f.HoldsFrom, posts = f.Posts, flagged = f.Flagged }),
        draftedBy = Q.Member(c, k.DraftedBy) is { } m ? new { id = m.Id, handle = m.Handle, displayName = m.DisplayName } : null,
        draftedAt = k.DraftedAt, confirmed = k.Confirmed,
        correctedBy = k.CorrectedBy is { } cb && Q.Member(c, cb) is { } p ? new { id = p.Id, displayName = p.DisplayName } : null, correctedAt = k.CorrectedAt,
        canCorrect = Access.IsActivePerson(c, me) && Access.CanSee(c, k.Source.ChannelId, me),
    };

    /// <summary>For the sidebar's Library rows (bootstrap): the projects <paramref name="me"/> sees whose library is on.</summary>
    public static List<long> Bootstrap(SqliteConnection c, long me) =>
        c.Query<long>("SELECT project_id FROM libraries WHERE is_on=1 ORDER BY project_id").Where(p => Access.CanSeeProject(c, p, me)).ToList();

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
