using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// Card sources (docs/build/library.md, slice 6): Library's INLINE view of each card's sources and the posts its facts came from, built from
/// <c>library-{project}</c> and Conversation's removals, in the commit that removes something. <c>library_cards</c>: a card's source thread and
/// channel, its topics, and when a source went away, why (<c>due</c>): that is Withdraw on removal's to-do, and the catalogue's reads leave such a
/// card out from that commit on, before the async catalogue has caught up. <c>library_facts</c> and <c>library_fact_posts</c>: the facts still on
/// a card, when someone last touched each, whether it is flagged, what replaced it, and the posts each cites. Correct card, Flag fact and the
/// librarian's File card and Confirm card decide from it.
/// A redaction also rewrites the words of every fact that cited the redacted post, in the events that hold them (<c>FactRecorded</c>,
/// <c>CardCorrected</c>), as Conversation rewrites the post's own: the catalogue never keeps a copy of what a source no longer says.
/// </summary>
public sealed class CardSources : IInlineProjection
{
    public static readonly string[] Tables = ["library_fact_posts", "library_facts", "library_cards"];

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CardDrafted":
            case "CardFiled":           // the librarian's (slices 4 and 5): a thread, a document's named version or an artifact's version, in a thread
            {
                var source = e.Data.GetProperty("source");
                var topics = e.Data.GetProperty("topics").EnumerateArray().Select(t => Cards.TopicName(t.GetString() ?? "")).Where(t => t.Length > 0).ToList();
                var kind = source.GetProperty("kind").GetString() ?? "thread";
                var thread = source.GetProperty("threadId").GetInt64();
                long? version = source.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
                var sourceRef = kind switch { "document" => source.GetProperty("canvasId").GetInt64(), "artifact" => source.GetProperty("artifactId").GetInt64(), _ => thread };
                x.Execute(@"INSERT OR IGNORE INTO library_cards(card_id, project_id, source_kind, thread_id, channel_id, topics, source_ref, source_version)
                            VALUES (@card,@project,@kind,@thread,@channel,@topics,@sourceRef,@version)",
                    new { card = e.Str("cardId"), project = e.Long("projectId"), kind, thread, channel = source.GetProperty("channelId").GetInt64(), topics = JsonSerializer.Serialize(topics),
                          sourceRef, version });
                break;
            }
            case "FactRecorded":
            {
                var (fact, card) = (e.Str("factId"), e.Str("cardId"));
                if (x.Execute("INSERT OR IGNORE INTO library_facts(fact_id, card_id, touched_at) VALUES (@fact,@card,@at)", new { fact, card, at = e.OccurredAt }) == 0) return;
                if (e.Data.TryGetProperty("posts", out var posts) && posts.ValueKind == JsonValueKind.Array)
                    foreach (var p in posts.EnumerateArray())
                        x.Execute("INSERT OR IGNORE INTO library_fact_posts(post_id, fact_id, card_id) VALUES (@p,@fact,@card)", new { p = p.GetInt64(), fact, card });
                break;
            }
            case "CardCorrected":
            {
                var card = e.Str("cardId");
                foreach (var f in e.Data.GetProperty("facts").EnumerateArray())
                {
                    var fact = f.GetProperty("factId").GetString();
                    if (f.TryGetProperty("removed", out var r) && r.ValueKind == JsonValueKind.True)
                    {
                        x.Execute("DELETE FROM library_fact_posts WHERE fact_id=@fact", new { fact });
                        x.Execute("DELETE FROM library_facts WHERE fact_id=@fact", new { fact });
                    }
                    else x.Execute("UPDATE library_facts SET touched_at=@at, flagged=0 WHERE fact_id=@fact", new { fact, at = e.OccurredAt });     // a person looked at it
                }
                var removed = e.Data.GetProperty("topicsRemoved").EnumerateArray().Select(t => Cards.TopicKey(t.GetString() ?? "")).ToHashSet();
                if (removed.Count > 0 && x.Scalar<string?>("SELECT topics FROM library_cards WHERE card_id=@card", new { card }) is { } json)
                    x.Execute("UPDATE library_cards SET topics=@topics WHERE card_id=@card",
                        new { card, topics = JsonSerializer.Serialize((JsonSerializer.Deserialize<List<string>>(json) ?? []).Where(t => !removed.Contains(Cards.TopicKey(t)))) });
                break;
            }
            // the topics the librarian put a draft under when it confirmed it, and topics renamed or merged (slices 4 and 5)
            case "CardConfirmed":
                // the librarian looked at its facts: none is stale from here
                x.Execute("UPDATE library_facts SET touched_at=@at, flagged=0 WHERE card_id=@card", new { card = e.Str("cardId"), at = e.OccurredAt });
                x.Execute("UPDATE library_cards SET topics=@topics WHERE card_id=@card",
                    new { card = e.Str("cardId"), topics = JsonSerializer.Serialize(e.Data.GetProperty("topics").EnumerateArray().Select(t => Cards.TopicName(t.GetString() ?? "")).Where(t => t.Length > 0)) });
                break;
            case "TopicRenamed":
            case "TopicsMerged":
            {
                var into = Cards.TopicName((e.Type == "TopicRenamed" ? e.Str("to") : e.Str("into")) ?? "");
                var from = (e.Type == "TopicRenamed" ? [e.Str("topic") ?? ""] : e.Data.GetProperty("topics").EnumerateArray().Select(t => t.GetString() ?? "").ToList())
                    .Select(Cards.TopicKey).Append(Cards.TopicKey(into)).ToHashSet();
                foreach (var (card, json) in x.Query<(string, string)>("SELECT card_id, topics FROM library_cards WHERE project_id=@p", new { p = e.Long("projectId") }).ToList())
                {
                    var topics = JsonSerializer.Deserialize<List<string>>(json) ?? [];
                    if (!topics.Any(t => from.Contains(Cards.TopicKey(t)))) continue;
                    var moved = topics.Select(t => from.Contains(Cards.TopicKey(t)) ? into : t).DistinctBy(Cards.TopicKey).ToList();
                    x.Execute("UPDATE library_cards SET topics=@topics WHERE card_id=@card", new { card, topics = JsonSerializer.Serialize(moved) });
                }
                break;
            }
            // a later fact replaced it (slices 4 and 5): it was looked at, and what replaced it is what Library's commands link from now
            case "FactReplaced":
                x.Execute("UPDATE library_facts SET replaced_by=@by, flagged=0, touched_at=@at WHERE fact_id=@old", new { by = e.Str("factId"), old = e.Str("replaces"), at = e.OccurredAt });
                break;
            case "CardWithdrawn":
                x.Execute("UPDATE library_cards SET withdrawn=1, due=NULL, due_post=NULL, due_position=NULL WHERE card_id=@card", new { card = e.Str("cardId") });
                break;
            case "FactFlagged":
                x.Execute("UPDATE library_facts SET flagged=1 WHERE fact_id=@fact", new { fact = e.Str("factId") });
                break;

            // a source goes away: the card's withdrawal is due, whether or not the library is on
            case "MessageRedacted":
            case "MessageDeleted":
            {
                var p = e.Long("postId");
                var why = e.Type == "MessageRedacted" ? "redacted" : "deleted";
                // a thread card's opening post is its source; a document's or an artifact's card goes only with a post its facts cite
                x.Execute(@"UPDATE library_cards SET due=@why, due_post=@p, due_position=@pos WHERE withdrawn=0 AND due IS NULL
                    AND ((source_kind='thread' AND thread_id=@p) OR card_id IN (SELECT card_id FROM library_fact_posts WHERE post_id=@p))", new { p, why, pos = e.Position });
                if (e.Type == "MessageRedacted") RewriteFacts(x, p);
                break;
            }
            case "ChannelDeleted":
                x.Execute("UPDATE library_cards SET due='channel deleted', due_post=NULL, due_position=@pos WHERE withdrawn=0 AND due IS NULL AND channel_id=@ch",
                    new { ch = e.Long("channelId"), pos = e.Position });
                break;
            // an artifact's version redacted (every version, when it names none): a card filed about it loses its source
            case "ArtifactRedacted":
                x.Execute(@"UPDATE library_cards SET due='artifact redacted', due_post=NULL, due_position=@pos WHERE withdrawn=0 AND due IS NULL
                    AND source_kind='artifact' AND source_ref=@artifact AND (@version IS NULL OR source_version=@version)",
                    new { artifact = e.Long("artifactId"), version = e.LongOrNull("version"), pos = e.Position });
                break;
        }
    }

    /// <summary>The words of every fact that cited <paramref name="postId"/> become <see cref="Redaction.Text"/> in the events that hold them: the
    /// fact as recorded, and any correction of it.</summary>
    static void RewriteFacts(ProjectionContext x, long postId)
    {
        var cited = x.Query<(string Fact, string Card)>(@"SELECT json_extract(data,'$.factId'), json_extract(data,'$.cardId') FROM events
            WHERE type='FactRecorded' AND EXISTS (SELECT 1 FROM json_each(data,'$.posts') WHERE value=@postId)", new { postId }).ToList();
        if (cited.Count == 0) return;
        x.Execute(@"UPDATE events SET data=json_set(data,'$.text',@r,'$.redacted',json('true'))
            WHERE type='FactRecorded' AND EXISTS (SELECT 1 FROM json_each(data,'$.posts') WHERE value=@postId)", new { postId, r = Redaction.Text });
        var facts = cited.Select(c => c.Fact).ToHashSet();
        var cards = cited.Select(c => c.Card).Distinct().ToList();
        foreach (var (position, data) in x.Query<(long, string)>("SELECT position, data FROM events WHERE type='CardCorrected' AND json_extract(data,'$.cardId') IN @cards", new { cards }).ToList())
        {
            var o = JsonNode.Parse(data)!.AsObject();
            var changed = false;
            foreach (var f in o["facts"]!.AsArray().OfType<JsonObject>())
                if (facts.Contains((string?)f["factId"] ?? "") && f["text"] is not null) { f["text"] = Redaction.Text; changed = true; }
            if (changed) x.Execute("UPDATE events SET data=@data WHERE position=@position", new { position, data = o.ToJsonString() });
        }
    }
}
