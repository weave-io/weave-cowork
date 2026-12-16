using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// The Catalogue (docs/build/library.md, slice 3): an ASYNC projection of the <c>library-{project}</c> streams, checkpointed and rebuildable from
/// zero. Cards (<c>catalogue_cards</c>), each card's sources (<c>catalogue_sources</c>: the thread it was drafted from and its channel), its
/// topics (<c>catalogue_topics</c>, <c>catalogue_card_topics</c>: names as the drafts give them, trimmed, compared without case), its facts
/// (<c>catalogue_facts</c>), its source's title (<c>catalogue_titles</c>, from Conversation's ThreadResolved and ThreadRenamed) and full text
/// (<c>catalogue_fts</c>: title, topics, facts). Slice 6: <c>CardCorrected</c> changes a card's facts and topics and says who corrected it,
/// <c>FactFlagged</c> marks a fact possibly out of date (a correction of it takes that off), and <c>CardWithdrawn</c> takes the card, its facts and
/// its words out, leaving only what the Library screen's banner says (<c>catalogue_withdrawals</c>: no fact's words). Everything it needs is in the events, so a rebuild comes to the same rows. Who may see a card is NOT stored here: it follows from its sources' channels, checked in the query (<see cref="Catalogue"/>).
/// A card's vector (<c>catalogue_vectors</c>, slice 7) is made by the vectoriser (<see cref="VectorFiller"/>) after this projection, outside its
/// transaction; whatever changes the card's facts, topics or title deletes it (triggers, 069_library_vectors.sql), so it's made again.
/// </summary>
public sealed class CatalogueProjection : IAsyncProjection
{
    public string Name => "catalogue";
    public string Title => "Library catalogue";
    public string[] Tables => ["catalogue_vectors", "catalogue_fts", "catalogue_facts", "catalogue_card_topics", "catalogue_topics", "catalogue_sources", "catalogue_cards", "catalogue_titles", "catalogue_withdrawals"];

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CardDrafted":
                AddCard(x, e, "drafted");
                break;
            case "CardFiled":
                AddCard(x, e, "filed");
                break;
            case "CardConfirmed":
            {
                var n = x.Scalar<long?>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId = e.Str("cardId") });
                if (n is null) return;
                x.Execute("UPDATE catalogue_cards SET confirmed=1, confirmed_by=@by WHERE n=@n", new { n, by = e.Long("agentId") });
                x.Execute("UPDATE catalogue_facts SET flagged=0 WHERE card_n=@n", new { n });          // the librarian looked at its facts: none is possibly out of date
                x.Execute("DELETE FROM catalogue_card_topics WHERE card_n=@n", new { n });          // the topics the librarian mapped the draft's onto
                AddTopics(x, n.Value, e.Long("projectId"), e);
                break;
            }
            case "FactReplaced":
                x.Execute(@"UPDATE catalogue_facts SET replaced_by=@by, replaced_at=(SELECT COALESCE(k.source_at, k.drafted_at) FROM catalogue_facts f JOIN catalogue_cards k ON k.n = f.card_n WHERE f.id=@by)
                            WHERE id=@old", new { by = e.Str("factId"), old = e.Str("replaces") });
                break;
            case "TopicAdded":
            {
                var name = Cards.TopicName(e.Str("topic") ?? "");
                x.Execute("INSERT OR IGNORE INTO catalogue_topics(project_id, key, name) VALUES (@project,@key,@name)", new { project = e.Long("projectId"), key = Cards.TopicKey(name), name });
                break;
            }
            case "TopicRenamed":
                Move(x, e.Long("projectId"), [e.Str("topic") ?? ""], Cards.TopicName(e.Str("to") ?? ""));
                break;
            case "TopicsMerged":
                Move(x, e.Long("projectId"), e.Data.GetProperty("topics").EnumerateArray().Select(t => t.GetString() ?? "").ToList(), Cards.TopicName(e.Str("into") ?? ""));
                break;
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
            case "CardCorrected":
            {
                var n = x.Scalar<long?>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId = e.Str("cardId") });
                if (n is null) return;
                foreach (var f in e.Data.GetProperty("facts").EnumerateArray())
                {
                    var id = f.GetProperty("factId").GetString();
                    if (f.TryGetProperty("removed", out var r) && r.ValueKind == JsonValueKind.True) { x.Execute("DELETE FROM catalogue_facts WHERE id=@id AND card_n=@n", new { id, n }); continue; }
                    if (f.TryGetProperty("text", out var text)) x.Execute("UPDATE catalogue_facts SET text=@text WHERE id=@id AND card_n=@n", new { id, n, text = text.GetString() });
                    if (f.TryGetProperty("holdsFrom", out var from)) x.Execute("UPDATE catalogue_facts SET holds_from=@from WHERE id=@id AND card_n=@n", new { id, n, from = from.GetString() });
                    x.Execute("UPDATE catalogue_facts SET flagged=0 WHERE id=@id AND card_n=@n", new { id, n });
                }
                foreach (var t in e.Data.GetProperty("topicsRemoved").EnumerateArray())
                    x.Execute("DELETE FROM catalogue_card_topics WHERE card_n=@n AND key=@key", new { n, key = Cards.TopicKey(t.GetString() ?? "") });
                x.Execute("UPDATE catalogue_cards SET corrected_by=@by, corrected_at=@at WHERE n=@n", new { n, by = e.ActorId, at = e.OccurredAt });
                // the card's words again, from what it says now
                x.Execute(@"UPDATE catalogue_fts SET
                        topics = COALESCE((SELECT group_concat(name, char(10)) FROM (SELECT t.name FROM catalogue_card_topics ct JOIN catalogue_topics t ON t.project_id=ct.project_id AND t.key=ct.key WHERE ct.card_n=@n ORDER BY ct.ord)), ''),
                        facts = COALESCE((SELECT group_concat(text, char(10)) FROM (SELECT text FROM catalogue_facts WHERE card_n=@n ORDER BY position)), '')
                    WHERE rowid=@n", new { n });
                break;
            }
            case "FactFlagged":
                x.Execute("UPDATE catalogue_facts SET flagged=1 WHERE id=@id", new { id = e.Str("factId") });
                break;
            // a source went away: the card leaves the catalogue with its facts and words; the banner keeps only where, when, why and how many
            case "CardWithdrawn":
            {
                var cardId = e.Str("cardId");
                var n = x.Scalar<long?>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId });
                var source = e.Data.GetProperty("source");
                var facts = n is null ? 0 : x.Scalar<int>("SELECT COUNT(*) FROM catalogue_facts WHERE card_n=@n", new { n });
                var removed = e.Data.TryGetProperty("removedFacts", out var rf) && rf.ValueKind == JsonValueKind.Array ? rf.EnumerateArray().Select(f => f.GetString()).ToList() : [];
                var only = n is null || removed.Count == 0 ? 0 : x.Scalar<int>("SELECT COUNT(*) FROM catalogue_facts WHERE card_n=@n AND id IN @removed", new { n, removed });
                x.Execute(@"INSERT OR IGNORE INTO catalogue_withdrawals(card_id, project_id, thread_id, channel_id, why, post_id, facts, facts_only, withdrawn_at, position)
                    VALUES (@cardId,@project,@thread,@channel,@why,@post,@facts,@only,@at,@pos)",
                    new { cardId, project = e.Long("projectId"), thread = source.GetProperty("threadId").GetInt64(), channel = source.GetProperty("channelId").GetInt64(),
                          why = e.Str("why") ?? "withdrawn", post = e.LongOrNull("postId"), facts, only, at = e.OccurredAt, pos = e.Position });
                if (n is null) return;
                x.Execute("DELETE FROM catalogue_fts WHERE rowid=@n", new { n });
                x.Execute("DELETE FROM catalogue_facts WHERE card_n=@n", new { n });
                x.Execute("DELETE FROM catalogue_card_topics WHERE card_n=@n", new { n });
                x.Execute("DELETE FROM catalogue_sources WHERE card_n=@n", new { n });
                x.Execute("DELETE FROM catalogue_cards WHERE n=@n", new { n });
                break;
            }
        }
    }

    /// <summary>A card an agent drafted or the librarian filed: the card, its source (a thread, a document's named version, an artifact's
    /// version), its topics, and its words.</summary>
    static void AddCard(ProjectionContext x, StoredEvent e, string how)
    {
        var cardId = e.Str("cardId")!; var project = e.Long("projectId");
        var source = e.Data.GetProperty("source");
        var sourceAt = source.TryGetProperty("at", out var at) && at.ValueKind == JsonValueKind.Number ? at.GetInt64() : e.OccurredAt;
        var added = x.Execute(@"INSERT OR IGNORE INTO catalogue_cards(id, project_id, drafted_by, drafted_at, position, how, source_at, confirmed) VALUES (@cardId,@project,@by,@at,@pos,@how,@sourceAt,@confirmed)",
            new { cardId, project, by = e.Long("agentId"), at = e.OccurredAt, pos = e.Position, how, sourceAt, confirmed = how == "filed" ? 1 : 0 });
        if (added == 0) return;                 // an event seen twice adds nothing
        var n = x.Scalar<long>("SELECT n FROM catalogue_cards WHERE id=@cardId", new { cardId });
        var kind = source.GetProperty("kind").GetString() ?? "thread";
        var thread = source.GetProperty("threadId").GetInt64();
        var refId = kind switch { "document" => source.GetProperty("canvasId").GetInt64(), "artifact" => source.GetProperty("artifactId").GetInt64(), _ => thread };
        int? version = source.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        var given = source.TryGetProperty("title", out var tt) ? tt.GetString() : null;
        x.Execute("INSERT OR IGNORE INTO catalogue_sources(card_n, kind, ref_id, channel_id, thread_id, version, title) VALUES (@n,@kind,@refId,@channel,@thread,@version,@given)",
            new { n, kind, refId, channel = source.GetProperty("channelId").GetInt64(), thread, version, given });
        var title = (kind == "thread" ? x.Scalar<string?>("SELECT title FROM catalogue_titles WHERE thread_id=@thread", new { thread }) : null) ?? given ?? "";
        x.Execute("INSERT INTO catalogue_fts(rowid, title, topics, facts) VALUES (@n,@title,'','')", new { n, title });
        AddTopics(x, n, project, e);
    }

    /// <summary>The card's topics, from the event's, in its order, and its words for them.</summary>
    static void AddTopics(ProjectionContext x, long n, long project, StoredEvent e)
    {
        var ord = 0;
        foreach (var name in e.Data.GetProperty("topics").EnumerateArray().Select(t => Cards.TopicName(t.GetString() ?? "")).Where(t => t.Length > 0))
        {
            var key = Cards.TopicKey(name);
            x.Execute("INSERT OR IGNORE INTO catalogue_topics(project_id, key, name) VALUES (@project,@key,@name)", new { project, key, name });
            x.Execute("INSERT OR IGNORE INTO catalogue_card_topics(card_n, project_id, key, ord) VALUES (@n,@project,@key,@ord)", new { n, project, key, ord = ord++ });
        }
        Words(x, n);
    }

    /// <summary>Topics renamed or merged into <paramref name="into"/>: their cards move under it (each keeps its place in the card's list), and
    /// they leave the catalogue.</summary>
    static void Move(ProjectionContext x, long project, IReadOnlyList<string> from, string into)
    {
        var key = Cards.TopicKey(into);
        x.Execute("INSERT INTO catalogue_topics(project_id, key, name) VALUES (@project,@key,@into) ON CONFLICT(project_id, key) DO UPDATE SET name=@into", new { project, key, into });
        var moved = new HashSet<long>(x.Query<long>("SELECT card_n FROM catalogue_card_topics WHERE project_id=@project AND key=@key", new { project, key }));
        foreach (var f in from.Select(Cards.TopicKey).Where(k => k != key).Distinct())
        {
            moved.UnionWith(x.Query<long>("SELECT card_n FROM catalogue_card_topics WHERE project_id=@project AND key=@f", new { project, f }));
            x.Execute(@"INSERT OR IGNORE INTO catalogue_card_topics(card_n, project_id, key, ord)
                        SELECT card_n, project_id, @key, ord FROM catalogue_card_topics WHERE project_id=@project AND key=@f", new { project, key, f });
            x.Execute("DELETE FROM catalogue_card_topics WHERE project_id=@project AND key=@f", new { project, f });
            x.Execute("DELETE FROM catalogue_topics WHERE project_id=@project AND key=@f", new { project, f });
        }
        foreach (var n in moved) Words(x, n);
    }

    /// <summary>The card's topics as words to search.</summary>
    static void Words(ProjectionContext x, long n) =>
        x.Execute(@"UPDATE catalogue_fts SET topics=(SELECT COALESCE(group_concat(name, char(10)), '') FROM (SELECT t.name FROM catalogue_card_topics ct
                        JOIN catalogue_topics t ON t.project_id = ct.project_id AND t.key = ct.key WHERE ct.card_n=@n ORDER BY ct.ord)) WHERE rowid=@n", new { n });
}
