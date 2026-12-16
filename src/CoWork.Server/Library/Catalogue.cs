using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One fact on a card; <paramref name="Flagged"/>: nobody has confirmed, corrected or replaced it in six months, so it may be out of date.</summary>
public sealed record CatalogueFact(string Id, string Text, string? HoldsFrom, long[] Posts, bool Flagged = false);
/// <summary>What a card was written from: a thread (its root post's id), in a channel, by its title.</summary>
public sealed record CatalogueSource(string Kind, long ThreadId, long ChannelId, string? ChannelName, string Title);
public sealed record CatalogueCard(string Id, long ProjectId, string? Project, CatalogueSource Source, IReadOnlyList<string> Topics, IReadOnlyList<CatalogueFact> Facts,
    long DraftedBy, long DraftedAt, bool Confirmed, long? CorrectedBy = null, long? CorrectedAt = null);
public sealed record CatalogueTopic(string Name, int Cards);
/// <summary>A card withdrawn because a source went away: where (its thread, by its title, and channel), why, when, and how many facts it had and
/// how many came only from what went away.</summary>
public sealed record CatalogueWithdrawal(string CardId, long ThreadId, long ChannelId, string? ChannelName, string Title, string Why, long? PostId, int Facts, int FactsOnly, long At);

/// <summary>
/// Reading the Catalogue (<see cref="CatalogueProjection"/>). The rule everywhere: a card is seen only by someone who sees every one of its
/// sources' channels, as one SQL condition, so counts and lists are of what the reader may see. People: <see cref="Access.SeesChannel"/>; agents:
/// what they may read from their thread (<see cref="AgentReads.Sql"/>), as cowork_search's.
/// </summary>
public static class Catalogue
{
    sealed class Row
    {
        public long N { get; set; } public string Id { get; set; } = ""; public long ProjectId { get; set; } public long DraftedBy { get; set; } public long DraftedAt { get; set; }
        public bool Confirmed { get; set; } public long? CorrectedBy { get; set; } public long? CorrectedAt { get; set; }
    }

    /// <summary>The card <c>k</c> is seen by <c>@m</c>: none of its sources is in a channel <c>@m</c> doesn't see (a deleted channel is seen by nobody).
    /// And no source of it has gone away: from the commit that removed one (Card sources, inline), before the catalogue has caught up with the
    /// card's withdrawal, nobody reads it.</summary>
    static string Sees(string visibility) =>
        $"NOT EXISTS (SELECT 1 FROM catalogue_sources s WHERE s.card_n = k.n AND s.channel_id NOT IN (SELECT ch.id FROM channels ch WHERE {visibility}))"
        + " AND NOT EXISTS (SELECT 1 FROM library_cards lc WHERE lc.card_id = k.id AND (lc.withdrawn = 1 OR lc.due IS NOT NULL))";

    /// <summary>A project's topics with how many cards each has that <paramref name="me"/> may see; topics with none aren't listed.</summary>
    public static List<CatalogueTopic> Topics(SqliteConnection c, long projectId, long me, string? visibility = null) =>
        c.Query<(string Name, int Cards)>($@"SELECT t.name, COUNT(*) FROM catalogue_topics t
                JOIN catalogue_card_topics ct ON ct.project_id = t.project_id AND ct.key = t.key
                JOIN catalogue_cards k ON k.n = ct.card_n
            WHERE t.project_id=@projectId AND {Sees(visibility ?? Access.SeesChannel)}
            GROUP BY t.key ORDER BY t.name COLLATE NOCASE", new { projectId, m = me })
            .Select(x => new CatalogueTopic(x.Name, x.Cards)).ToList();

    /// <summary>
    /// The cards <paramref name="me"/> may see: in one project or all, under one topic (compared without case) or any, matching
    /// <paramref name="query"/>'s words (the source's title and the topics weigh 4x the facts) or all of them, newest first. With the query's
    /// <paramref name="vector"/> (slice 7), cards close to it in meaning are found too, though they share none of its words: the two lists are
    /// fused (<see cref="VectorMath.Fuse"/>), and the same rule decides which cards either may return.
    /// </summary>
    public static List<CatalogueCard> Cards(SqliteConnection c, long me, string? visibility = null, long? projectId = null, string? topic = null, string? query = null, int limit = 50,
        QueryVector? vector = null)
    {
        var match = SearchQuery.Parse(query).Match();
        var key = string.IsNullOrWhiteSpace(topic) ? null : CoWork.Server.Cards.TopicKey(topic);      // the Cards command's rule: compared without case
        // which cards the reader may have: the project, the topic, and every source in a channel they see
        var mine = (projectId is null ? "" : " AND k.project_id=@projectId")
            + (key is null ? "" : " AND k.n IN (SELECT card_n FROM catalogue_card_topics WHERE key=@key)")
            + " AND " + Sees(visibility ?? Access.SeesChannel);
        var args = new { match, projectId, key, m = me, limit, model = vector?.Model };
        List<long> ns;
        if (match is null)
            ns = c.Query<long>("SELECT k.n FROM catalogue_cards k WHERE 1=1" + mine + " ORDER BY k.drafted_at DESC, k.n DESC LIMIT @limit", args).ToList();
        else
        {
            var words = c.Query<long>("SELECT k.n FROM catalogue_fts JOIN catalogue_cards k ON k.n = catalogue_fts.rowid WHERE catalogue_fts MATCH @match" + mine
                + " ORDER BY bm25(catalogue_fts, 4.0, 4.0, 1.0), k.n DESC LIMIT 100", args).ToList();
            var near = vector is null ? [] : Vectors.Nearest(c, "SELECT k.n, v.vector FROM catalogue_vectors v JOIN catalogue_cards k ON k.n = v.card_n WHERE v.model=@model" + mine, args, vector);
            ns = VectorMath.Fuse(words, near).Take(limit).ToList();
        }
        var rows = c.Query<Row>("SELECT k.n, k.id, k.project_id, k.drafted_by, k.drafted_at, k.confirmed, k.corrected_by, k.corrected_at FROM catalogue_cards k WHERE k.n IN @ns", new { ns }).ToDictionary(r => r.N);
        return ns.Select(n => Card(c, rows[n])).ToList();
    }

    static CatalogueCard Card(SqliteConnection c, Row r)
    {
        var source = c.QueryFirst<(string Kind, long RefId, long ChannelId)>("SELECT kind, ref_id, channel_id FROM catalogue_sources WHERE card_n=@n ORDER BY rowid LIMIT 1", new { n = r.N });
        var topics = c.Query<string>("SELECT t.name FROM catalogue_card_topics ct JOIN catalogue_topics t ON t.project_id = ct.project_id AND t.key = ct.key WHERE ct.card_n=@n ORDER BY ct.ord", new { n = r.N }).ToList();
        var facts = c.Query<(string Id, string Text, string? HoldsFrom, string Posts, bool Flagged)>("SELECT id, text, holds_from, posts, flagged FROM catalogue_facts WHERE card_n=@n ORDER BY position", new { n = r.N })
            .Select(f => new CatalogueFact(f.Id, f.Text, f.HoldsFrom, JsonSerializer.Deserialize<long[]>(f.Posts) ?? [], f.Flagged)).ToList();
        // the source's title as the catalogue keeps it from Conversation's events; its channel's name is read as it is now (crossings.c4)
        var title = c.ExecuteScalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@t", new { t = source.RefId }) ?? $"Thread {source.RefId}";
        return new CatalogueCard(r.Id, r.ProjectId, Projects.Get(c, r.ProjectId)?.Name, new CatalogueSource(source.Kind, source.RefId, source.ChannelId, Q.Channel(c, source.ChannelId)?.Name, title),
            topics, facts, r.DraftedBy, r.DraftedAt, r.Confirmed, r.CorrectedBy, r.CorrectedAt);
    }

    /// <summary>One card <paramref name="me"/> may see, by its id, in <paramref name="projectId"/>; null when there's no such card or they may not.</summary>
    public static CatalogueCard? Card(SqliteConnection c, long projectId, string cardId, long me)
    {
        var row = c.QueryFirstOrDefault<Row>($@"SELECT k.n, k.id, k.project_id, k.drafted_by, k.drafted_at, k.confirmed, k.corrected_by, k.corrected_at FROM catalogue_cards k
            WHERE k.id=@cardId AND k.project_id=@projectId AND {Sees(Access.SeesChannel)}", new { cardId, projectId, m = me });
        return row is null ? null : Card(c, row);
    }

    /// <summary>The cards withdrawn in a project since <paramref name="since"/> (unix ms) whose source's channel <paramref name="me"/> sees, newest
    /// first: what the Library screen's banner says.</summary>
    public static List<CatalogueWithdrawal> Withdrawals(SqliteConnection c, long projectId, long me, long since) =>
        c.Query<(string CardId, long ThreadId, long ChannelId, string Why, long? PostId, int Facts, int FactsOnly, long At)>($@"SELECT w.card_id, w.thread_id, w.channel_id, w.why, w.post_id,
                w.facts, w.facts_only, w.withdrawn_at FROM catalogue_withdrawals w
            WHERE w.project_id=@projectId AND w.withdrawn_at>=@since AND w.channel_id IN (SELECT ch.id FROM channels ch WHERE {Access.SeesChannel})
            ORDER BY w.withdrawn_at DESC, w.position DESC LIMIT 5", new { projectId, since, m = me })
            .Select(w => new CatalogueWithdrawal(w.CardId, w.ThreadId, w.ChannelId, Q.Channel(c, w.ChannelId)?.Name,
                c.ExecuteScalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@t", new { t = w.ThreadId }) ?? $"Thread {w.ThreadId}",
                w.Why, w.PostId, w.Facts, w.FactsOnly, w.At)).ToList();
}
