using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public sealed record CatalogueFact(string Id, string Text, string? HoldsFrom, long[] Posts);
/// <summary>What a card was written from: a thread (its root post's id), in a channel, by its title.</summary>
public sealed record CatalogueSource(string Kind, long ThreadId, long ChannelId, string? ChannelName, string Title);
public sealed record CatalogueCard(string Id, long ProjectId, string? Project, CatalogueSource Source, IReadOnlyList<string> Topics, IReadOnlyList<CatalogueFact> Facts,
    long DraftedBy, long DraftedAt, bool Confirmed);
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
        public bool Confirmed { get; set; }
    }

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
                ? "SELECT k.n, k.id, k.project_id, k.drafted_by, k.drafted_at, k.confirmed FROM catalogue_cards k WHERE 1=1"
                : "SELECT k.n, k.id, k.project_id, k.drafted_by, k.drafted_at, k.confirmed FROM catalogue_fts JOIN catalogue_cards k ON k.n = catalogue_fts.rowid WHERE catalogue_fts MATCH @match")
            + (projectId is null ? "" : " AND k.project_id=@projectId")
            + (key is null ? "" : " AND k.n IN (SELECT card_n FROM catalogue_card_topics WHERE key=@key)")
            + " AND " + Sees(visibility ?? Access.SeesChannel)
            + (match is null ? " ORDER BY k.drafted_at DESC, k.n DESC" : " ORDER BY bm25(catalogue_fts, 4.0, 4.0, 1.0), k.n DESC")
            + " LIMIT @limit";
        var rows = c.Query<Row>(sql, new { match, projectId, key, m = me, limit }).ToList();
        return rows.Select(r => Card(c, r)).ToList();
    }

    static CatalogueCard Card(SqliteConnection c, Row r)
    {
        var source = c.QueryFirst<(string Kind, long RefId, long ChannelId)>("SELECT kind, ref_id, channel_id FROM catalogue_sources WHERE card_n=@n ORDER BY rowid LIMIT 1", new { n = r.N });
        var topics = c.Query<string>("SELECT t.name FROM catalogue_card_topics ct JOIN catalogue_topics t ON t.project_id = ct.project_id AND t.key = ct.key WHERE ct.card_n=@n ORDER BY ct.ord", new { n = r.N }).ToList();
        var facts = c.Query<(string Id, string Text, string? HoldsFrom, string Posts)>("SELECT id, text, holds_from, posts FROM catalogue_facts WHERE card_n=@n ORDER BY position", new { n = r.N })
            .Select(f => new CatalogueFact(f.Id, f.Text, f.HoldsFrom, JsonSerializer.Deserialize<long[]>(f.Posts) ?? [])).ToList();
        // the source's title as the catalogue keeps it from Conversation's events; its channel's name is read as it is now (crossings.c4)
        var title = c.ExecuteScalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@t", new { t = source.RefId }) ?? $"Thread {source.RefId}";
        return new CatalogueCard(r.Id, r.ProjectId, Projects.Get(c, r.ProjectId)?.Name, new CatalogueSource(source.Kind, source.RefId, source.ChannelId, Q.Channel(c, source.ChannelId)?.Name, title),
            topics, facts, r.DraftedBy, r.DraftedAt, r.Confirmed);
    }
}
