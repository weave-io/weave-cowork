namespace CoWork.Server;

/// <summary>
/// Prompts to send (Runners): what an agent's runner still has to be given, read from the events. A reply a task took (`TaskTookReply`, in
/// task-{thread}-{agent}), or a `MessageDelivered` stored before tasks or sent by the system, is waiting until a `TurnStarted` with its turn id
/// follows it in the thread; a requeued `TurnInterrupted` after that puts it back. The runner's position (`runner_positions`) is the event
/// position up to which nothing is waiting, so a runner that connects (or a server that pumps) reads only what came after it. A prompt whose
/// thread is gone (channel or root post deleted) is no longer anyone's to hear.
/// </summary>
public static class Deliveries
{
    /// <summary>The prompts waiting for @agentId as the log stood at <paramref name="upTo"/> (an SQL expression for a position): events after it
    /// don't exist yet, so a reply taken later isn't waiting and a turn started later hasn't taken its prompt.</summary>
    private static string Core(string upTo) => $@"FROM (
            SELECT position, data, correlation, on_behalf_of, CAST(substr(stream_id, 8) AS INTEGER) AS thread_id FROM events
            WHERE type='MessageDelivered' AND json_extract(data, '$.agentId')=@agentId
            UNION ALL
            SELECT position, data, correlation, on_behalf_of, json_extract(data, '$.threadId') AS thread_id FROM events
            WHERE type='TaskTookReply' AND json_extract(data, '$.agentId')=@agentId) d
        WHERE d.position <= {upTo}
          AND d.position > COALESCE((SELECT position FROM runner_positions WHERE agent_id=@agentId), 0)
          AND EXISTS (SELECT 1 FROM threads t JOIN posts p ON p.id=t.root_id AND p.deleted=0 WHERE t.root_id = d.thread_id)
          AND NOT EXISTS (SELECT 1 FROM events s WHERE s.stream_id='thread-' || d.thread_id AND s.type='TurnStarted' AND s.correlation=d.correlation AND s.position>d.position AND s.position <= {upTo}
              AND NOT EXISTS (SELECT 1 FROM events r WHERE r.stream_id=s.stream_id AND r.type='TurnInterrupted' AND r.correlation=s.correlation AND r.position>s.position AND r.position <= {upTo}
                  AND json_extract(r.data,'$.requeued')=1))";

    /// <summary>The whole log: what is waiting now.</summary>
    private static readonly string Now = Core(long.MaxValue.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private const string RowColumns = @"SELECT d.position AS Position, d.thread_id AS ThreadId, json_extract(d.data,'$.text') AS Text, d.correlation AS Turn, d.on_behalf_of AS Behalf,
        json_extract(d.data,'$.postId') AS PostId, json_extract(d.data,'$.byAgent') AS ByAgent, json_extract(d.data,'$.turn') AS SaidIn ";

    /// <summary>The prompts waiting for @agentId, oldest first.</summary>
    public static readonly string Queued = RowColumns + Now + " ORDER BY d.position";

    /// <summary>The prompts for @agentId that were waiting when the event at @upTo was recorded, oldest first. A projection applying that event
    /// asks this, so a rebuild (which has the whole log) sees what the live server saw.</summary>
    public static readonly string QueuedUpTo = RowColumns + Core("@upTo") + " ORDER BY d.position";

    /// <summary>The posts waiting for @agentId in the thread stream @stream (a reply waiting for its sandbox shows that it waits).</summary>
    public static readonly string QueuedPostsIn = "SELECT json_extract(d.data,'$.postId') " + Now + " AND 'thread-' || d.thread_id=@stream ORDER BY d.position";

    /// <summary>How many are waiting for @agentId in the thread stream @stream.</summary>
    public static readonly string QueuedIn = "SELECT COUNT(*) " + Now + " AND 'thread-' || d.thread_id=@stream";

    /// <summary>One waiting prompt. <see cref="Text"/> is the prompt itself for a stored MessageDelivered; a reply a task took has none: it points
    /// at <see cref="PostId"/> (a person's post), or at what <see cref="ByAgent"/> said in turn <see cref="SaidIn"/>, and is wrapped when it's sent.</summary>
    public sealed class Row
    {
        public long Position { get; set; } public long ThreadId { get; set; } public string? Text { get; set; } public string? Turn { get; set; } public long? Behalf { get; set; }
        public long? PostId { get; set; } public long? ByAgent { get; set; } public string? SaidIn { get; set; }
    }

    /// <summary>Moves the agent's runner position forward to just before the oldest prompt still waiting, or to <paramref name="at"/> when none is.
    /// <paramref name="pullBackTo"/>: a prompt at that position is waiting again, so the position first goes back before it.</summary>
    public static void Advance(ProjectionContext x, long agentId, long at, long? pullBackTo)
    {
        var current = x.Scalar<long?>("SELECT position FROM runner_positions WHERE agent_id=@agentId", new { agentId }) ?? 0;
        if (pullBackTo is { } p) current = Math.Min(current, p - 1);
        x.Execute("INSERT OR REPLACE INTO runner_positions(agent_id, position) VALUES (@agentId,@current)", new { agentId, current });
        var oldest = x.Scalar<long?>("SELECT MIN(Position) FROM (" + QueuedUpTo + ")", new { agentId, upTo = at });   // only the log up to the event being applied
        x.Execute("UPDATE runner_positions SET position=@position WHERE agent_id=@agentId", new { agentId, position = oldest is { } o ? o - 1 : at });
    }
}

/// <summary>Redaction: the content of a message is replaced, in the projection and in the events that hold it; the fact that it was said stays.</summary>
public static class Redaction
{
    public const string Text = "[redacted]";

    public static void RewriteEvents(ProjectionContext x, long postId)
    {
        var args = new { postId, r = Text };
        x.Execute("UPDATE events SET data=json_set(data,'$.body',@r,'$.redacted',json('true')) WHERE type IN ('MessagePosted','MessageEdited') AND json_extract(data,'$.postId')=@postId", args);
        x.Execute("UPDATE events SET data=json_set(data,'$.text',@r,'$.redacted',json('true')) WHERE type IN ('MessageDelivered','AgentReplied') AND json_extract(data,'$.postId')=@postId", args);
        // the exact prompt a turn was sent, when it was this post (an agent's turn records every post it was about)
        x.Execute(@"UPDATE events SET data=json_set(data,'$.prompt',@r,'$.redacted',json('true')) WHERE type='TurnStarted' AND json_extract(data,'$.prompt') IS NOT NULL
            AND (json_extract(data,'$.postId')=@postId OR EXISTS (SELECT 1 FROM json_each(data,'$.postIds') WHERE value=@postId))", args);
    }
}
