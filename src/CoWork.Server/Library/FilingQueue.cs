using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One source in a filing queue, as the queue's readers see it. <see cref="Source"/> is how tools name it (thread-42, document-7-v4,
/// artifact-9-v2); <see cref="CardId"/> is set when an agent drafted a card of it, which waits to be confirmed.</summary>
public sealed class QueuedSource
{
    public long ProjectId { get; set; }
    public string Kind { get; set; } = "";
    public long RefId { get; set; }
    public int Version { get; set; }
    public long ChannelId { get; set; }
    public string? ChannelName { get; set; }
    public long ThreadId { get; set; }
    public string Title { get; set; } = "";
    public string? Name { get; set; }
    public string How { get; set; } = "";
    public long? FinishedBy { get; set; }
    public long FinishedAt { get; set; }
    public string? CardId { get; set; }
    public long? DraftedBy { get; set; }
    public string State { get; set; } = "";
    public string Source => FilingQueue.SourceId(Kind, RefId, Version);
}

/// <summary>A project with sources waiting to be filed, and who holds its librarian role.</summary>
public sealed class ProjectWaiting
{
    public long ProjectId { get; set; }
    public long HolderId { get; set; }
    public int Waiting { get; set; }
}

/// <summary>
/// The filing queue (docs/build/library.md, slices 4 and 5): an inline view, kept by <see cref="LibraryProjection"/>, of the finished sources not
/// yet filed in each project whose library was on when they finished. A resolved thread with no card (ThreadResolved; ThreadArchived for a thread
/// never resolved, as the thread-lifecycle board says), a draft to confirm (CardDrafted: the thread's row then waits for its draft), a document's
/// named version (DocumentVersionNamed) and an artifact's version (ArtifactPublished; a newer version of either takes the older's place, and a
/// document's own artifact version waits as the document). Emptied by CardFiled, CardConfirmed and SourceSkipped; a row stays once handled, so a
/// source is filed once. It also keeps what Library's commands decide from: each project's facts (<c>library_facts</c>: what replaced them) and
/// topics (<c>library_topics</c>), and each topic change for the leads (<c>library_topic_changes</c>).
/// Who may see a waiting source is NOT stored: it follows from its channel, checked in the query, as the catalogue's rule.
/// </summary>
public static class FilingQueue
{
    public static string SourceId(string kind, long refId, int version) => kind == "thread" ? $"thread-{refId}" : $"{kind}-{refId}-v{version}";

    /// <summary>thread-42, document-7-v4, artifact-9-v2 (spaces, "version" and any case too); null when it names none.</summary>
    public static (string Kind, long RefId, int Version)? ParseSource(string? s)
    {
        var m = System.Text.RegularExpressions.Regex.Match(s?.Trim() ?? "", @"^(thread|document|artifact)[\s_-]*(\d+)(?:[\s_-]*v(?:ersion)?[\s_-]*(\d+))?$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var kind = m.Groups[1].Value.ToLowerInvariant();
        var version = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        if (kind == "thread" ? version != 0 : version == 0) return null;
        return (kind, long.Parse(m.Groups[2].Value), version);
    }

    // ---- the inline view ----

    public static void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ThreadResolved":
            {
                var t = ThreadProjection.ThreadOf(e); var channel = e.Long("channelId");
                if (t == 0 || OnIn(x, channel) is not { } project) return;
                x.Execute(@"INSERT INTO filing_queue(project_id, kind, ref_id, version, channel_id, thread_id, title, how, finished_by, finished_at, position)
                            VALUES (@project,'thread',@t,0,@channel,@t,@title,'resolved',@by,@at,@pos)
                            ON CONFLICT(project_id, kind, ref_id, version) DO UPDATE SET title=@title, how='resolved', finished_by=@by, finished_at=@at WHERE state='waiting' AND card_id IS NULL",
                    new { project, t, channel, title = e.Str("title") ?? ThreadTitle(x, t), by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ThreadArchived":
            {
                // a thread nobody resolved is finished when it's archived (the thread-lifecycle board); one that was resolved is queued already
                var t = e.Long("threadId"); var channel = e.Long("channelId");
                if (OnIn(x, channel) is not { } project) return;
                x.Execute(@"INSERT OR IGNORE INTO filing_queue(project_id, kind, ref_id, version, channel_id, thread_id, title, how, finished_by, finished_at, position)
                            VALUES (@project,'thread',@t,0,@channel,@t,@title,'archived',@by,@at,@pos)",
                    new { project, t, channel, title = ThreadTitle(x, t), by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ThreadRenamed":
            {
                var t = ThreadProjection.ThreadOf(e);
                if (e.Str("title") is { Length: > 0 } title) x.Execute("UPDATE filing_queue SET title=@title WHERE kind='thread' AND ref_id=@t AND state='waiting'", new { t, title });
                break;
            }
            case "DocumentVersionNamed":
            {
                var canvas = e.Long("canvasId"); var channel = e.Long("channelId");
                if (OnIn(x, channel) is not { } project) return;
                // the document's own artifact version (DocumentArtifacts) is the same text: it waits as the document
                if (e.LongOrNull("artifactId") is { } artifact)
                    x.Execute("DELETE FROM filing_queue WHERE kind='artifact' AND ref_id=@artifact AND version=@v AND state='waiting'", new { artifact, v = e.LongOrNull("artifactVersion") ?? 0 });
                x.Execute("DELETE FROM filing_queue WHERE kind='document' AND ref_id=@canvas AND state='waiting'", new { canvas });      // the newest version waits
                x.Execute(@"INSERT OR IGNORE INTO filing_queue(project_id, kind, ref_id, version, channel_id, thread_id, title, name, how, finished_by, finished_at, position)
                            VALUES (@project,'document',@canvas,@number,@channel,@thread,@title,@name,'named',@by,@at,@pos)",
                    new { project, canvas, number = e.Long("number"), channel, thread = e.LongOrNull("threadId") ?? 0,
                        title = x.Scalar<string?>("SELECT title FROM canvases WHERE id=@canvas", new { canvas }) ?? $"Document {canvas}",       // Artifacts' table (crossings.c4)
                        name = e.Str("name"), by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ArtifactPublished":
            {
                var artifact = e.Long("artifactId"); var channel = e.Long("channelId");
                if (OnIn(x, channel) is not { } project) return;
                x.Execute("DELETE FROM filing_queue WHERE kind='artifact' AND ref_id=@artifact AND state='waiting'", new { artifact });     // the newest version waits
                x.Execute(@"INSERT OR IGNORE INTO filing_queue(project_id, kind, ref_id, version, channel_id, thread_id, title, how, finished_by, finished_at, position)
                            VALUES (@project,'artifact',@artifact,@version,@channel,@thread,@title,'published',@by,@at,@pos)",
                    new { project, artifact, version = e.Long("version"), channel, thread = ThreadProjection.ThreadOf(e), title = e.Str("title") ?? $"Artifact {artifact}",
                        by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ArtifactRedacted":
            {
                var artifact = e.Long("artifactId");
                if (e.LongOrNull("version") is { } v) x.Execute("DELETE FROM filing_queue WHERE kind='artifact' AND ref_id=@artifact AND version=@v AND state='waiting'", new { artifact, v });
                else x.Execute("DELETE FROM filing_queue WHERE kind='artifact' AND ref_id=@artifact AND state='waiting'", new { artifact });
                break;
            }
            case "ChannelDeleted":
                x.Execute("DELETE FROM filing_queue WHERE channel_id=@ch AND state='waiting'", new { ch = e.Long("channelId") });
                break;

            // cards: a draft waits to be confirmed; a filed, confirmed or skipped source leaves the queue
            case "CardDrafted":
            {
                var project = e.Long("projectId"); var source = e.Data.GetProperty("source");
                var t = source.GetProperty("threadId").GetInt64(); var channel = source.GetProperty("channelId").GetInt64();
                x.Execute(@"INSERT INTO filing_queue(project_id, kind, ref_id, version, channel_id, thread_id, title, how, finished_by, finished_at, card_id, drafted_by, position)
                            VALUES (@project,'thread',@t,0,@channel,@t,@title,'resolved',@agent,@at,@card,@agent,@pos)
                            ON CONFLICT(project_id, kind, ref_id, version) DO UPDATE SET card_id=@card, drafted_by=@agent, state='waiting', done_by=NULL, done_at=NULL, why=NULL",
                    new { project, t, channel, title = ThreadTitle(x, t), agent = e.Long("agentId"), at = e.OccurredAt, card = e.Str("cardId"), pos = e.Position });
                Topics(x, project, e);
                break;
            }
            case "CardFiled":
            {
                var project = e.Long("projectId"); var (kind, refId, version) = SourceOf(e.Data.GetProperty("source"));
                x.Execute("UPDATE filing_queue SET state='filed', card_id=@card, done_by=@by, done_at=@at WHERE project_id=@project AND kind=@kind AND ref_id=@refId AND version=@version",
                    new { project, kind, refId, version, card = e.Str("cardId"), by = e.ActorId, at = e.OccurredAt });
                Topics(x, project, e);
                break;
            }
            case "CardConfirmed":
                x.Execute("UPDATE filing_queue SET state='confirmed', done_by=@by, done_at=@at WHERE card_id=@card", new { card = e.Str("cardId"), by = e.ActorId, at = e.OccurredAt });
                Topics(x, e.Long("projectId"), e);
                break;
            case "SourceSkipped":
            {
                var (kind, refId, version) = SourceOf(e.Data.GetProperty("source"));
                x.Execute("UPDATE filing_queue SET state='skipped', why=@why, done_by=@by, done_at=@at WHERE project_id=@project AND kind=@kind AND ref_id=@refId AND version=@version",
                    new { project = e.Long("projectId"), kind, refId, version, why = e.Str("why"), by = e.ActorId, at = e.OccurredAt });
                break;
            }
            // slice 6's CardWithdrawn puts its source back with WaitAgain

            case "FactRecorded":
            {
                var card = e.Str("cardId");
                x.Execute("INSERT OR IGNORE INTO library_facts(id, project_id, card_id, channel_id) VALUES (@id,@project,@card,@channel)",
                    new { id = e.Str("factId"), project = e.Long("projectId"), card, channel = x.Scalar<long?>("SELECT channel_id FROM filing_queue WHERE card_id=@card", new { card }) ?? 0 });
                break;
            }
            case "FactReplaced":
                x.Execute("UPDATE library_facts SET replaced_by=@by WHERE id=@old", new { by = e.Str("factId"), old = e.Str("replaces") });
                break;

            case "TopicAdded":
            {
                var project = e.Long("projectId"); var name = Cards.TopicName(e.Str("topic") ?? "");
                x.Execute("INSERT INTO library_topics(project_id, key, name, added) VALUES (@project,@key,@name,1) ON CONFLICT(project_id, key) DO UPDATE SET added=1",
                    new { project, key = Cards.TopicKey(name), name });
                Changed(x, e, "added", [name], null);
                break;
            }
            case "TopicRenamed":
            {
                var project = e.Long("projectId"); var from = e.Str("topic") ?? ""; var to = Cards.TopicName(e.Str("to") ?? "");
                Move(x, project, [from], to);
                Changed(x, e, "renamed", [from], to);
                break;
            }
            case "TopicsMerged":
            {
                var project = e.Long("projectId"); var into = Cards.TopicName(e.Str("into") ?? "");
                var merged = e.Data.GetProperty("topics").EnumerateArray().Select(t => t.GetString() ?? "").ToList();
                Move(x, project, merged, into);
                Changed(x, e, "merged", merged, into);
                break;
            }
        }
    }

    /// <summary>The seam for withdrawing a card (slice 6): its source waits again, with no card.</summary>
    public static void WaitAgain(ProjectionContext x, string cardId) =>
        x.Execute("UPDATE filing_queue SET state='waiting', card_id=NULL, drafted_by=NULL, done_by=NULL, done_at=NULL, why=NULL WHERE card_id=@cardId", new { cardId });

    /// <summary>The project of the channel, when its library is on (Conversation's channels: crossings.c4); else null.</summary>
    static long? OnIn(ProjectionContext x, long channel) =>
        x.Scalar<long?>("SELECT ch.project_id FROM channels ch JOIN libraries l ON l.project_id = ch.project_id AND l.is_on = 1 WHERE ch.id=@channel", new { channel });

    /// <summary>A thread's title: the one it was given, else its opening post's first line (Conversation's threads and posts: crossings.c4).</summary>
    static string ThreadTitle(ProjectionContext x, long t)
    {
        var title = x.Scalar<string?>("SELECT title FROM threads WHERE root_id=@t", new { t });
        if (!string.IsNullOrWhiteSpace(title)) return title;
        var body = x.Scalar<string?>("SELECT body FROM posts WHERE id=@t", new { t }) ?? "";
        var line = body.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        return line.Length == 0 ? $"Thread {t}" : line.Length > 120 ? line[..120].TrimEnd() + "…" : line;
    }

    static (string Kind, long RefId, int Version) SourceOf(JsonElement s)
    {
        var kind = s.GetProperty("kind").GetString() ?? "thread";
        return kind switch
        {
            "document" => (kind, s.GetProperty("canvasId").GetInt64(), s.GetProperty("version").GetInt32()),
            "artifact" => (kind, s.GetProperty("artifactId").GetInt64(), s.GetProperty("version").GetInt32()),
            _ => (kind, s.GetProperty("threadId").GetInt64(), 0),
        };
    }

    /// <summary>A card's topics join the project's (as first given).</summary>
    static void Topics(ProjectionContext x, long project, StoredEvent e)
    {
        if (!e.Data.TryGetProperty("topics", out var topics) || topics.ValueKind != JsonValueKind.Array) return;
        foreach (var t in topics.EnumerateArray())
        {
            var name = Cards.TopicName(t.GetString() ?? "");
            if (name.Length > 0) x.Execute("INSERT OR IGNORE INTO library_topics(project_id, key, name) VALUES (@project,@key,@name)", new { project, key = Cards.TopicKey(name), name });
        }
    }

    /// <summary>Topics renamed or merged into <paramref name="into"/>: they leave the list, and <paramref name="into"/> is a topic the librarian keeps.</summary>
    static void Move(ProjectionContext x, long project, IEnumerable<string> from, string into)
    {
        var key = Cards.TopicKey(into);
        foreach (var f in from.Select(Cards.TopicKey).Where(k => k != key))
            x.Execute("DELETE FROM library_topics WHERE project_id=@project AND key=@f", new { project, f });
        x.Execute("INSERT INTO library_topics(project_id, key, name, added) VALUES (@project,@key,@into,1) ON CONFLICT(project_id, key) DO UPDATE SET name=@into, added=1", new { project, key, into });
    }

    static void Changed(ProjectionContext x, StoredEvent e, string kind, IReadOnlyList<string> topics, string? into) =>
        x.Execute("INSERT OR IGNORE INTO library_topic_changes(position, project_id, kind, topics, into_topic, changed_by, at) VALUES (@pos,@project,@kind,@topics,@into,@by,@at)",
            new { pos = e.Position, project = e.Long("projectId"), kind, topics = JsonSerializer.Serialize(topics), into, by = e.ActorId, at = e.OccurredAt });

    // ---- reading it ----

    const string Select = @"SELECT q.project_id, q.kind, q.ref_id, q.version, q.channel_id, ch.name AS channel_name, q.thread_id, q.title, q.name, q.how, q.finished_by,
            q.finished_at, q.card_id, q.drafted_by, q.state
        FROM filing_queue q JOIN channels ch ON ch.id = q.channel_id JOIN libraries l ON l.project_id = q.project_id AND l.is_on = 1";

    /// <summary>What waits in <paramref name="projectId"/>'s queue that <paramref name="me"/> may see (<paramref name="visibility"/>: a condition on
    /// <c>ch</c> and <c>@m</c>, <see cref="Access.SeesChannel"/> or an agent's boundary), oldest first. Nothing while the library is off.</summary>
    public static List<QueuedSource> Waiting(SqliteConnection c, long projectId, long me, string visibility) =>
        c.Query<QueuedSource>($"{Select} WHERE q.project_id=@projectId AND q.state='waiting' AND {visibility} ORDER BY q.position", new { projectId, m = me }).ToList();

    /// <summary>One source in a project's queue, whatever its state.</summary>
    public static QueuedSource? Find(SqliteConnection c, long projectId, string kind, long refId, int version) =>
        c.QueryFirstOrDefault<QueuedSource>($"{Select} WHERE q.project_id=@projectId AND q.kind=@kind AND q.ref_id=@refId AND q.version=@version", new { projectId, kind, refId, version });

    /// <summary>
    /// The filing rounds' to-do, for when they're built: each project whose library is on, with a holder and sources waiting. (A round that is
    /// open will leave its project out.)
    /// </summary>
    public static List<ProjectWaiting> ProjectsWaiting(SqliteConnection c) =>
        c.Query<ProjectWaiting>(@"SELECT q.project_id, l.holder_id, COUNT(*) AS waiting FROM filing_queue q
            JOIN libraries l ON l.project_id = q.project_id AND l.is_on = 1 AND l.holder_id IS NOT NULL
            WHERE q.state='waiting' GROUP BY q.project_id ORDER BY q.project_id").ToList();

    public sealed class TopicChange
    {
        public long Position { get; set; }
        public string Kind { get; set; } = "";
        public string Topics { get; set; } = "[]";
        public string? IntoTopic { get; set; }
        public long? ChangedBy { get; set; }
        public long At { get; set; }
    }

    /// <summary>The project's topic changes, newest first.</summary>
    public static List<TopicChange> TopicChanges(SqliteConnection c, long projectId, int limit = 50) =>
        c.Query<TopicChange>("SELECT position, kind, topics, into_topic, changed_by, at FROM library_topic_changes WHERE project_id=@projectId ORDER BY position DESC LIMIT @limit", new { projectId, limit }).ToList();
}
