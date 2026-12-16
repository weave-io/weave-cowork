using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// The Catalogue (docs/build/library.md, slice 3): an ASYNC projection of the <c>library-{project}</c> streams, checkpointed and rebuildable from
/// zero. Cards (<c>catalogue_cards</c>), each card's sources (<c>catalogue_sources</c>: the thread it was drafted from and its channel), its
/// topics (<c>catalogue_topics</c>, <c>catalogue_card_topics</c>: names as the drafts give them, trimmed, compared without case), its facts
/// (<c>catalogue_facts</c>), its source's title (<c>catalogue_titles</c>, from Conversation's ThreadResolved and ThreadRenamed) and full text
/// (<c>catalogue_fts</c>: title, topics, facts). Everything it needs is in the events, so a rebuild comes to the same rows. Who may see a card is NOT stored here: it follows from its sources' channels, checked in the query (<see cref="Catalogue"/>).
/// </summary>
public sealed class CatalogueProjection : IAsyncProjection
{
    public string Name => "catalogue";
    public string Title => "Library catalogue";
    public string[] Tables => ["catalogue_fts", "catalogue_facts", "catalogue_card_topics", "catalogue_topics", "catalogue_sources", "catalogue_cards", "catalogue_titles"];

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CardDrafted":
            {
                var cardId = e.Str("cardId")!; var project = e.Long("projectId");
                var added = x.Execute(@"INSERT OR IGNORE INTO catalogue_cards(id, project_id, drafted_by, drafted_at, position) VALUES (@cardId,@project,@by,@at,@pos)",
                    new { cardId, project, by = e.Long("agentId"), at = e.OccurredAt, pos = e.Position });
                if (added == 0) return;                 // an event seen twice adds nothing
                var n = x.Scalar<long>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId });
                var source = e.Data.GetProperty("source");
                x.Execute("INSERT OR IGNORE INTO catalogue_sources(card_n, kind, ref_id, channel_id) VALUES (@n,@kind,@ref,@channel)",
                    new { n, kind = source.GetProperty("kind").GetString(), @ref = source.GetProperty("threadId").GetInt64(), channel = source.GetProperty("channelId").GetInt64() });
                var topics = e.Data.GetProperty("topics").EnumerateArray().Select(t => Cards.TopicName(t.GetString() ?? "")).Where(t => t.Length > 0).ToList();
                var ord = 0;
                foreach (var name in topics)
                {
                    var key = Cards.TopicKey(name);
                    x.Execute("INSERT OR IGNORE INTO catalogue_topics(project_id, key, name) VALUES (@project,@key,@name)", new { project, key, name });
                    x.Execute("INSERT OR IGNORE INTO catalogue_card_topics(card_n, project_id, key, ord) VALUES (@n,@project,@key,@ord)", new { n, project, key, ord = ord++ });
                }
                var title = x.Scalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@t", new { t = source.GetProperty("threadId").GetInt64() }) ?? "";
                x.Execute("INSERT INTO catalogue_fts(rowid, title, topics, facts) VALUES (@n,@title,@topics,'')", new { n, title, topics = string.Join('\n', topics) });
                break;
            }
            // the source's title, from Conversation's events: an outcome names a thread unless someone has named it, and a name renames it
            case "ThreadResolved":
            case "ThreadRenamed":
            {
                var t = ThreadProjection.ThreadOf(e); var title = e.Str("title");
                if (t == 0 || string.IsNullOrEmpty(title)) return;
                var named = e.Type == "ThreadRenamed";
                var changed = named
                    ? x.Execute("INSERT INTO catalogue_titles(thread_id, title, named) VALUES (@t,@title,1) ON CONFLICT(thread_id) DO UPDATE SET title=@title, named=1", new { t, title })
                    : x.Execute("INSERT INTO catalogue_titles(thread_id, title) VALUES (@t,@title) ON CONFLICT(thread_id) DO UPDATE SET title=@title WHERE named=0", new { t, title });
                if (changed > 0)
                    x.Execute("UPDATE catalogue_fts SET title=@title WHERE rowid IN (SELECT card_n FROM catalogue_sources WHERE kind='thread' AND ref_id=@t)", new { t, title });
                break;
            }
            case "FactRecorded":
            {
                var n = x.Scalar<long?>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId = e.Str("cardId") });
                if (n is null) return;
                var text = e.Str("text") ?? "";
                var posts = e.Data.TryGetProperty("posts", out var p) && p.ValueKind == JsonValueKind.Array ? p.GetRawText() : "[]";
                var added = x.Execute(@"INSERT OR IGNORE INTO catalogue_facts(id, card_n, text, holds_from, posts, recorded_at, position) VALUES (@id,@n,@text,@from,@posts,@at,@pos)",
                    new { id = e.Str("factId"), n, text, from = e.Str("holdsFrom"), posts, at = e.OccurredAt, pos = e.Position });
                if (added > 0) x.Execute("UPDATE catalogue_fts SET facts = CASE WHEN facts = '' THEN @text ELSE facts || char(10) || @text END WHERE rowid=@n", new { n, text });
                break;
            }
        }
    }
}
