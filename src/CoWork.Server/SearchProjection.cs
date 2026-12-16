namespace CoWork.Server;

/// <summary>
/// The search index: an SQLite FTS5 table (`porter unicode61`, so "rounds" finds "rounding") of what people and agents wrote.
/// One document per post (`MessagePosted`) and one per agent answer (`AgentReplied` segments are appended to it as they come).
/// A deleted or redacted message leaves the index for good; a deleted channel takes its documents with it. An archived thread's documents stay,
/// marked archived.
/// A document canvas is one search document, found by its title and its latest named version's text (`DocumentVersionNamed`; a newer version's
/// words replace the older's). An artifact is one, found by the title and path of its latest version that isn't redacted, worked out again from
/// Artifacts' own tables on every `ArtifactPublished` and `ArtifactRedacted`, so a rebuild comes to the same rows; with every version redacted
/// it leaves the index. Its files' contents aren't in the events, so they aren't searched (a document artifact's text comes through its
/// document's named versions).
/// A document's vector (search_vectors, Library slice 7) is made by the vectoriser (<see cref="VectorFiller"/>) after this projection; a newer
/// named version deletes it, so it's made again from the new words, and it goes with its document.
/// Who may see a document is NOT stored here: it follows from its channel, checked in the query (<see cref="Search"/>).
/// </summary>
public sealed class SearchProjection : IAsyncProjection
{
    public string Name => "search";
    public string Title => "Search";
    public string[] Tables => new[] { "search_vectors", "search_fts", "search_docs" };

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "MessagePosted":
            {
                var post = e.Long("postId");
                var id = Add(x, "message", post, e.Long("channelId"), e.LongOrNull("threadId"), e.ActorId, e);
                if (id is not null) x.Execute("INSERT INTO search_fts(rowid, title, body) VALUES (@id,'',@body)", new { id, body = e.Str("body") ?? "" });
                break;
            }
            // an edit: the message is found by its new words, not its old ones
            case "MessageEdited":
                x.Execute("UPDATE search_fts SET body=@body WHERE rowid=(SELECT id FROM search_docs WHERE kind='message' AND ref_id=@post AND gone=0)", new { body = e.Str("body") ?? "", post = e.Long("postId") });
                break;
            case "AgentReplied":
            {
                var post = e.Long("postId"); var text = e.Str("text") ?? "";
                var doc = x.Query<(long Id, bool Gone)>("SELECT id, gone FROM search_docs WHERE kind='message' AND ref_id=@post", new { post }).FirstOrDefault();
                if (doc.Id == 0)
                {
                    var thread = ThreadProjection.ThreadOf(e);
                    var id = Add(x, "message", post, e.Long("channelId"), thread == 0 ? null : thread, e.ActorId, e);
                    if (id is not null) x.Execute("INSERT INTO search_fts(rowid, title, body) VALUES (@id,'',@text)", new { id, text });
                }
                else if (!doc.Gone && text.Length > 0)
                    x.Execute("UPDATE search_fts SET body = body || @text WHERE rowid=@id", new { id = doc.Id, text });
                break;
            }
            case "ThreadResolved":
            {
                // an outcome is a document of its own: its title ranks higher than its summary
                var post = e.Long("postId");
                var id = Add(x, "outcome", post, e.Long("channelId"), ThreadProjection.ThreadOf(e), e.Long("agentId"), e);
                if (id is not null) x.Execute("INSERT INTO search_fts(rowid, title, body) VALUES (@id,@title,@summary)", new { id, title = e.Str("title") ?? "", summary = e.Str("summary") ?? "" });
                NameThread(x, ThreadProjection.ThreadOf(e), e.Str("title"), onlyIfUnnamed: true);         // the outcome names the thread, unless someone has
                break;
            }
            case "ThreadRenamed":
                NameThread(x, ThreadProjection.ThreadOf(e), e.Str("title"), onlyIfUnnamed: false);
                break;
            // a thread's end: found as before, marked archived; nothing leaves the index
            case "ThreadArchived":
                x.Execute("UPDATE search_docs SET archived=1 WHERE thread_id=@t OR (kind='message' AND ref_id=@t)", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "ThreadStarted":
                // the opening post belongs to its thread from now on (a thread's id is its root post's id)
                x.Execute("UPDATE search_docs SET thread_id=@r WHERE kind='message' AND ref_id=@r", new { r = e.Long("rootId") });
                break;
            case "MessageDeleted":
            case "MessageRedacted":
            {
                // a redacted message is found by nothing it used to say: its words leave the index, not just the projection's copy
                var post = e.Long("postId");
                x.Execute("DELETE FROM search_fts WHERE rowid IN (SELECT id FROM search_docs WHERE kind='message' AND ref_id=@post)", new { post });
                x.Execute("UPDATE search_docs SET gone=1 WHERE kind='message' AND ref_id=@post", new { post });
                break;
            }
            case "DocumentVersionNamed":
            {
                var canvas = e.Long("canvasId");
                var title = x.Scalar<string?>("SELECT title FROM canvases WHERE id=@canvas", new { canvas }) ?? "";
                var id = x.Scalar<long?>("SELECT id FROM search_docs WHERE kind='document' AND ref_id=@canvas", new { canvas })
                    ?? Add(x, "document", canvas, e.Long("channelId"), e.LongOrNull("threadId"), e.ActorId, e)!.Value;
                x.Execute("UPDATE search_docs SET author_id=@by, position=@pos, occurred_at=@at WHERE id=@id", new { id, by = e.ActorId, pos = e.Position, at = e.OccurredAt });
                Words(x, id, title, e.Str("text") ?? "");
                x.Execute("DELETE FROM search_vectors WHERE doc_id=@id", new { id });       // its meaning changed with its words: the vectoriser makes it again
                break;
            }
            case "ArtifactPublished":
            {
                var artifact = e.Long("artifactId");
                Add(x, "artifact", artifact, e.Long("channelId"), ThreadProjection.ThreadOf(e), e.ActorId, e);
                IndexArtifact(x, artifact, e);
                break;
            }
            case "ArtifactRedacted":
                IndexArtifact(x, e.Long("artifactId"), e);
                break;
            case "ChannelDeleted":
            {
                var ch = e.Long("channelId");
                x.Execute("DELETE FROM search_fts WHERE rowid IN (SELECT id FROM search_docs WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM search_docs WHERE channel_id=@ch", new { ch });
                break;
            }
        }
    }

    /// <summary>An artifact as Artifacts' tables have it now: found by its latest version that isn't redacted (its title, and its path), or not
    /// at all when every version is.</summary>
    private static void IndexArtifact(ProjectionContext x, long artifact, StoredEvent e)
    {
        var id = x.Scalar<long?>("SELECT id FROM search_docs WHERE kind='artifact' AND ref_id=@artifact", new { artifact });
        if (id is null) return;
        var latest = x.Query<(string Title, string Path, long By, long At)>(@"SELECT v.title, a.path, v.published_by, v.created_at
            FROM artifacts a JOIN artifact_versions v ON v.artifact_id = a.id WHERE a.id=@artifact AND v.redacted=0 ORDER BY v.version DESC LIMIT 1", new { artifact }).ToList();
        if (latest.Count == 0)
        {
            // every version redacted: found by nothing it used to say
            x.Execute("DELETE FROM search_fts WHERE rowid=@id", new { id });
            x.Execute("UPDATE search_docs SET gone=1, position=@pos, occurred_at=@at WHERE id=@id", new { id, pos = e.Position, at = e.OccurredAt });
            return;
        }
        var v = latest[0];
        x.Execute("UPDATE search_docs SET gone=0, author_id=@by, position=@pos, occurred_at=@at WHERE id=@id", new { id, by = v.By, pos = e.Position, at = v.At });
        Words(x, id.Value, v.Title, v.Path);
    }

    /// <summary>What a document is found by, replacing what it was found by before.</summary>
    private static void Words(ProjectionContext x, long id, string title, string body)
    {
        x.Execute("DELETE FROM search_fts WHERE rowid=@id", new { id });
        x.Execute("INSERT INTO search_fts(rowid, title, body) VALUES (@id,@title,@body)", new { id, title, body });
    }

    /// <summary>A thread's title goes on its opening post's document (titles rank 4x), so the thread is found by its name.</summary>
    private static void NameThread(ProjectionContext x, long thread, string? title, bool onlyIfUnnamed)
    {
        if (thread == 0 || string.IsNullOrEmpty(title)) return;
        if (onlyIfUnnamed && x.Scalar<int>("SELECT COUNT(*) FROM search_docs WHERE kind='message' AND ref_id=@thread AND named=1", new { thread }) > 0) return;
        x.Execute("UPDATE search_fts SET title=@title WHERE rowid IN (SELECT id FROM search_docs WHERE kind='message' AND ref_id=@thread AND gone=0)", new { title, thread });
        if (!onlyIfUnnamed) x.Execute("UPDATE search_docs SET named=1 WHERE kind='message' AND ref_id=@thread", new { thread });
    }

    /// <summary>A new document; null when it already exists (an event seen twice adds nothing).</summary>
    private static long? Add(ProjectionContext x, string kind, long refId, long channel, long? thread, long? author, StoredEvent e)
    {
        var n = x.Execute(@"INSERT OR IGNORE INTO search_docs(kind, ref_id, channel_id, thread_id, author_id, position, occurred_at)
            VALUES (@kind,@refId,@channel,@thread,@author,@pos,@at)", new { kind, refId, channel, thread, author, pos = e.Position, at = e.OccurredAt });
        return n == 0 ? null : x.Scalar<long>("SELECT id FROM search_docs WHERE kind=@kind AND ref_id=@refId", new { kind, refId });
    }
}
