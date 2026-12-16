using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Threads to archive (Conversation, thread archive slice 4): a view of when each thread was done and when it last had a post, which
/// <see cref="ArchiveTimers"/> works through. A thread enters it when it starts; a post in it (someone's, or an agent's answer) moves its last
/// post on; resolving it marks it done
/// and reopening it (ThreadReopened, or a reply stored before Take reply recorded that, see <see cref="LogEras"/>) clears that; archiving takes it
/// out. Its only table is <c>threads_to_archive</c>.
/// </summary>
public sealed class ThreadsToArchive : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ThreadStarted":
                x.Execute("INSERT OR IGNORE INTO threads_to_archive(thread_id, done_at, last_post_at) VALUES (@t, NULL, @at)", new { t = e.Long("rootId"), at = e.OccurredAt });
                break;
            case "MessagePosted" when e.LongOrNull("threadId") is { } thread:
                x.Execute(@"INSERT INTO threads_to_archive(thread_id, done_at, last_post_at) VALUES (@thread, NULL, @at)
                    ON CONFLICT(thread_id) DO UPDATE SET last_post_at=MAX(last_post_at, excluded.last_post_at)", new { thread, at = e.OccurredAt });
                break;
            // an agent's answer is a post in the thread too: its last words move the last post on
            case "AgentReplied":
                x.Execute("UPDATE threads_to_archive SET last_post_at=MAX(last_post_at, @at) WHERE thread_id=@t", new { at = e.OccurredAt, t = ThreadProjection.ThreadOf(e) });
                break;
            case "ThreadResolved":
                x.Execute("UPDATE threads_to_archive SET done_at=@at WHERE thread_id=@t", new { at = e.OccurredAt, t = ThreadProjection.ThreadOf(e) });
                break;
            case "ThreadReopened":
            case "MessageDelivered" when !e.Bool("system") && LogEras.RepliesReopenedInProjections(x, e):
            case "TaskTookReply" when LogEras.RepliesReopenedInProjections(x, e):
                x.Execute("UPDATE threads_to_archive SET done_at=NULL WHERE thread_id=@t", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "ThreadArchived":
                x.Execute("DELETE FROM threads_to_archive WHERE thread_id=@t", new { t = ThreadProjection.ThreadOf(e) });
                break;
        }
    }
}

/// <summary>
/// Archive done and quiet threads (Conversation, thread archive slice 4, decisions 4 and 5): an automation over <see cref="ThreadsToArchive"/>
/// that sends Archive thread as CoWork (by nobody) for a done thread the setting's time after it was resolved (7 days unless changed), and for a
/// thread nobody resolved after <see cref="QuietSeconds"/> without a post. Neither while a turn runs or an ask waits in it. The sandbox reaper runs
/// it every second with the time; each round archives at most <see cref="PerRound"/> threads, oldest first, one per write, so a server with years
/// of threads catches up a little at a time without holding the write lock.
/// </summary>
public sealed class ArchiveTimers(Db db, IEventStore store, IConfiguration config)
{
    /// <summary>A done thread archives this long after it was resolved unless the setting says otherwise: 7 days. The setting's stored key is
    /// still <c>sandbox_retention_seconds</c> (SandboxRetentionSet), from when it kept a done thread's volume.</summary>
    public const int DefaultDoneSeconds = 7 * 24 * 3600;
    /// <summary>A thread nobody resolved archives after this long without a post: 30 days (agreed 16 December 2026; not a setting).
    /// COWORK_ARCHIVE_QUIET_SECONDS changes it, for the live checks.</summary>
    public const int DefaultQuietSeconds = 30 * 24 * 3600;
    /// <summary>The most threads one round archives.</summary>
    public const int PerRound = 25;

    /// <summary>Why CoWork archived a thread: it was done for the setting's time, or quiet for <see cref="QuietSeconds"/>.</summary>
    public const string Done = "done", Quiet = "quiet";

    public int QuietSeconds { get; } = int.TryParse(config["COWORK_ARCHIVE_QUIET_SECONDS"], out var s) && s > 0 ? s : DefaultQuietSeconds;

    /// <summary>How long a done thread stays before CoWork archives it (Where agents run › Sandboxes, "Archive a done thread after").</summary>
    public static int DoneSeconds(SqliteConnection c) =>
        int.TryParse(c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='sandbox_retention_seconds'"), out var s) && s > 0 ? s : DefaultDoneSeconds;

    const string Free = @"t.archived_at IS NULL
        AND NOT EXISTS (SELECT 1 FROM open_turns o WHERE o.thread_id=v.thread_id)
        AND NOT EXISTS (SELECT 1 FROM posts a WHERE a.thread_id=v.thread_id AND a.kind='ask' AND a.deleted=0 AND json_extract(a.meta,'$.status')='pending')";

    /// <summary>What the automation's to-do holds at <paramref name="now"/>: threads done for the setting's time, then threads quiet for
    /// <see cref="QuietSeconds"/>, oldest first, at most <paramref name="atMost"/>; with the rule and its time in seconds.</summary>
    public List<(long Thread, string Why, long After)> Due(long now, int atMost = PerRound)
    {
        using var c = db.Open();
        var done = DoneSeconds(c);
        var due = c.Query<long>(@"SELECT v.thread_id FROM threads_to_archive v JOIN threads t ON t.root_id=v.thread_id
            WHERE v.done_at IS NOT NULL AND v.done_at <= @before AND " + Free + " ORDER BY v.done_at LIMIT @atMost",
            new { before = now - done * 1000L, atMost }).Select(t => (t, Done, (long)done)).ToList();
        if (due.Count < atMost)
            due.AddRange(c.Query<long>(@"SELECT v.thread_id FROM threads_to_archive v JOIN threads t ON t.root_id=v.thread_id
                WHERE v.done_at IS NULL AND v.last_post_at <= @before AND " + Free + " ORDER BY v.last_post_at LIMIT @atMost",
                new { before = now - QuietSeconds * 1000L, atMost = atMost - due.Count }).Select(t => (t, Quiet, (long)QuietSeconds)));
        return due;
    }

    /// <summary>One round at <paramref name="now"/>: Archive thread, as CoWork, for each thread due. Archive thread checks again as it decides, so a
    /// thread that got a turn or an ask in the meantime stays. Returns how many it archived.</summary>
    public int Run(long now, int atMost = PerRound)
    {
        var archived = 0;
        foreach (var (thread, why, after) in Due(now, atMost))
        {
            ThreadCommands.ArchiveRefusal? refused = null;
            store.Append(ctx =>
            {
                var batch = new Batch();
                refused = ThreadCommands.ArchiveThread(ctx, batch, thread, by: null, why, after);
                return batch.Events;
            });
            if (refused is null) archived++;
        }
        return archived;
    }
}
