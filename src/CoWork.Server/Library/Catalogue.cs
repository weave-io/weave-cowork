using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One fact on a card; <paramref name="ReplacedBy"/>: the fact that replaced it, and when that fact's source finished.</summary>
public sealed record CatalogueFact(string Id, string Text, string? HoldsFrom, long[] Posts, string? ReplacedBy = null, long? ReplacedAt = null);
/// <summary>What a card was written from: a thread (its root post's id), a document's named version (its canvas) or an artifact's version, in a
/// thread and a channel, by its title.</summary>
public sealed record CatalogueSource(string Kind, long ThreadId, long ChannelId, string? ChannelName, string Title, long RefId = 0, int? Version = null);
/// <summary>A card: <paramref name="How"/> it came, drafted by an agent as it resolved its thread or filed by the librarian; who drafted or filed it
/// and when; <paramref name="SourceAt"/>, when its source finished; and whether the librarian confirmed it (a filed card is).</summary>
public sealed record CatalogueCard(string Id, long ProjectId, string? Project, CatalogueSource Source, IReadOnlyList<string> Topics, IReadOnlyList<CatalogueFact> Facts,
    long DraftedBy, long DraftedAt, bool Confirmed, string How = "drafted", long SourceAt = 0);
/// <summary>A fact under a topic: the fact, its card, and the facts it replaced (each with what it replaced in turn), newest first.</summary>
public sealed record TopicFact(CatalogueFact Fact, CatalogueCard Card, IReadOnlyList<TopicFact> Replaced);
/// <summary>A topic's facts as a reader sees them: those in force, newest first, each with what it replaced; and <paramref name="Earlier"/>, the
/// topic's replaced facts that no fact in force here shows (what replaced them is under another topic, or not the reader's to see).</summary>
public sealed record TopicFacts(string Topic, long ProjectId, string? Project, IReadOnlyList<TopicFact> InForce, IReadOnlyList<TopicFact> Earlier);
public sealed record CatalogueTopic(string Name, int Cards);

/// <summary>
/// Reading the Catalogue (<see cref="CatalogueProjection"/>). The rule everywhere: a card is seen only by someone who sees every one of its
/// sources' channels, as one SQL condition, so counts and lists are of what the reader may see. People: <see cref="Access.SeesChannel"/>; agents:
/// their boundary (<see cref="Search.AgentSees"/>), as cowork_search's.
/// </summary>
public static class Catalogue
{
    sealed class Row
    {
        public long N { get; set; } public string Id { get; set; } = ""; public long ProjectId { get; set; } public long DraftedBy { get; set; } public long DraftedAt { get; set; }
        public bool Confirmed { get; set; } public string How { get; set; } = "drafted"; public long? SourceAt { get; set; }
    }

    const string CardColumns = "k.n, k.id, k.project_id, k.drafted_by, k.drafted_at, k.confirmed, k.how, k.source_at";

    /// <summary>The card <c>k</c> is seen by <c>@m</c>: none of its sources is in a channel <c>@m</c> doesn't see (a deleted channel is seen by nobody).</summary>
    static string Sees(string visibility) =>
        $"NOT EXISTS (SELECT 1 FROM catalogue_sources s WHERE s.card_n = k.n AND s.channel_id NOT IN (SELECT ch.id FROM channels ch WHERE {visibility}))";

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
    /// <paramref name="query"/>'s words (the source's title and the topics weigh 4x the facts) or all of them, newest first.
    /// </summary>
    public static List<CatalogueCard> Cards(SqliteConnection c, long me, string? visibility = null, long? projectId = null, string? topic = null, string? query = null, int limit = 50)
    {
        var match = SearchQuery.Parse(query).Match();
        var key = string.IsNullOrWhiteSpace(topic) ? null : CoWork.Server.Cards.TopicKey(topic);      // the Cards command's rule: compared without case
        var sql = (match is null
                ? $"SELECT {CardColumns} FROM catalogue_cards k WHERE 1=1"
                : $"SELECT {CardColumns} FROM catalogue_fts JOIN catalogue_cards k ON k.n = catalogue_fts.rowid WHERE catalogue_fts MATCH @match")
            + (projectId is null ? "" : " AND k.project_id=@projectId")
            + (key is null ? "" : " AND k.n IN (SELECT card_n FROM catalogue_card_topics WHERE key=@key)")
            + " AND " + Sees(visibility ?? Access.SeesChannel)
            + (match is null ? " ORDER BY COALESCE(k.source_at, k.drafted_at) DESC, k.n DESC" : " ORDER BY bm25(catalogue_fts, 4.0, 4.0, 1.0), k.n DESC")
            + " LIMIT @limit";
        var rows = c.Query<Row>(sql, new { match, projectId, key, m = me, limit }).ToList();
        return rows.Select(r => Card(c, r)).ToList();
    }

    static CatalogueCard Card(SqliteConnection c, Row r)
    {
        var source = c.QueryFirst<(string Kind, long RefId, long ChannelId, long? ThreadId, int? Version, string? Title)>(
            "SELECT kind, ref_id, channel_id, thread_id, version, title FROM catalogue_sources WHERE card_n=@n ORDER BY rowid LIMIT 1", new { n = r.N });
        var thread = source.ThreadId ?? source.RefId;
        var topics = c.Query<string>("SELECT t.name FROM catalogue_card_topics ct JOIN catalogue_topics t ON t.project_id = ct.project_id AND t.key = ct.key WHERE ct.card_n=@n ORDER BY ct.ord", new { n = r.N }).ToList();
        var facts = c.Query<(string Id, string Text, string? HoldsFrom, string Posts, string? ReplacedBy, long? ReplacedAt)>(
                "SELECT id, text, holds_from, posts, replaced_by, replaced_at FROM catalogue_facts WHERE card_n=@n ORDER BY position", new { n = r.N })
            .Select(f => new CatalogueFact(f.Id, f.Text, f.HoldsFrom, JsonSerializer.Deserialize<long[]>(f.Posts) ?? [], f.ReplacedBy, f.ReplacedAt)).ToList();
        // a thread's title as the catalogue keeps it from Conversation's events, else as it was filed; its channel's name is read as it is now (crossings.c4)
        var title = (source.Kind == "thread" ? c.ExecuteScalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@t", new { t = thread }) : null)
            ?? source.Title ?? $"Thread {thread}";
        return new CatalogueCard(r.Id, r.ProjectId, Projects.Get(c, r.ProjectId)?.Name,
            new CatalogueSource(source.Kind, thread, source.ChannelId, Q.Channel(c, source.ChannelId)?.Name, title, source.RefId, source.Version),
            topics, facts, r.DraftedBy, r.DraftedAt, r.Confirmed, r.How, r.SourceAt ?? r.DraftedAt);
    }

    /// <summary>
    /// A topic's facts (Topic facts, slices 4 and 5) in a project, as <paramref name="me"/> may see them: the facts of the topic's cards that nothing
    /// replaced, newest first (by when their source finished), each with the facts it replaced and what those replaced, and the topic's other
    /// replaced facts under Earlier. Only cards whose every source the reader sees, the replaced ones too. Null when the reader sees no card under it.
    /// </summary>
    public static TopicFacts? FactsOf(SqliteConnection c, long projectId, string topic, long me, string? visibility = null)
    {
        var key = CoWork.Server.Cards.TopicKey(topic);
        var sees = Sees(visibility ?? Access.SeesChannel);
        var name = c.ExecuteScalar<string?>("SELECT name FROM catalogue_topics WHERE project_id=@projectId AND key=@key", new { projectId, key });
        if (name is null) return null;
        var rows = c.Query<Row>($@"SELECT {CardColumns} FROM catalogue_cards k WHERE k.project_id=@projectId
                AND k.n IN (SELECT card_n FROM catalogue_card_topics WHERE project_id=@projectId AND key=@key) AND {sees}", new { projectId, key, m = me }).ToList();
        if (rows.Count == 0) return null;
        var cards = rows.Select(r => Card(c, r)).ToDictionary(k => k.Id);
        var facts = cards.Values.SelectMany(k => k.Facts.Select(f => (Fact: f, Card: k))).ToList();

        // what a fact replaced, as far as the reader may see: any card of the project, under this topic or another
        var shown = new HashSet<string>();
        List<TopicFact> ReplacedBy(string factId, int depth)
        {
            if (depth > 20) return [];
            var older = c.Query<Row>($@"SELECT DISTINCT {CardColumns} FROM catalogue_cards k JOIN catalogue_facts f ON f.card_n = k.n
                    WHERE f.replaced_by=@factId AND k.project_id=@projectId AND {sees}", new { factId, projectId, m = me })
                .Select(r => cards.TryGetValue(r.Id, out var known) ? known : cards[r.Id] = Card(c, r))
                .SelectMany(k => k.Facts.Where(f => f.ReplacedBy == factId).Select(f => (Fact: f, Card: k)));
            return Newest(older).Where(x => shown.Add(x.Fact.Id)).Select(x => new TopicFact(x.Fact, x.Card, ReplacedBy(x.Fact.Id, depth + 1))).ToList();
        }
        var inForce = Newest(facts.Where(x => x.Fact.ReplacedBy is null)).Select(x => { shown.Add(x.Fact.Id); return x; }).ToList()
            .Select(x => new TopicFact(x.Fact, x.Card, ReplacedBy(x.Fact.Id, 0))).ToList();
        var earlier = Newest(facts.Where(x => x.Fact.ReplacedBy is not null && !shown.Contains(x.Fact.Id))).Select(x => new TopicFact(x.Fact, x.Card, [])).ToList();
        return new TopicFacts(name, projectId, Projects.Get(c, projectId)?.Name, inForce, earlier);

        static IEnumerable<(CatalogueFact Fact, CatalogueCard Card)> Newest(IEnumerable<(CatalogueFact Fact, CatalogueCard Card)> xs) =>
            xs.OrderByDescending(x => x.Card.SourceAt).ThenByDescending(x => x.Card.DraftedAt).ThenBy(x => x.Card.Id).ThenBy(x => x.Card.Facts.ToList().IndexOf(x.Fact));
    }

    /// <summary>The projects in which <paramref name="me"/> sees a card under <paramref name="topic"/> (compared without case).</summary>
    public static List<long> ProjectsWithTopic(SqliteConnection c, string topic, long me, string? visibility = null) =>
        c.Query<long>($@"SELECT DISTINCT k.project_id FROM catalogue_cards k JOIN catalogue_card_topics ct ON ct.card_n = k.n
            WHERE ct.key=@key AND {Sees(visibility ?? Access.SeesChannel)} ORDER BY k.project_id", new { key = CoWork.Server.Cards.TopicKey(topic), m = me }).ToList();
}
