using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Where a thread's work stands, as the post and the thread show it (mockups/cowork/projects.html, step 4): <c>waiting</c> for someone to
/// answer an ask, <c>working</c> while a turn runs, <c>starting</c> while a message waits for its agent (a sandbox on its way, a runner coming
/// back), <c>done</c> once an agent resolved it with an outcome, <c>lost</c> when its sandbox can't come back (its pool was removed). Waiting for a pool
/// that's offline is <c>waiting</c> with the pool's name and no person; <c>archived</c> once it has ended (with its outcome, if it was done). Null
/// when nothing is going on and it isn't done.
/// </summary>
public static class ThreadStatus
{
    public sealed record Status(string State, long? WaitingForId, string? WaitingFor, string? Outcome, long? OutcomePostId);

    public static Status? Of(SqliteConnection c, long rootId)
    {
        var t = c.QueryFirstOrDefault<(long Root, long? Resolved, long? Archived)>("SELECT root_id, resolved_post, archived_at FROM threads WHERE root_id=@rootId", new { rootId });
        if (t.Root == 0) return null;
        if (t.Archived is not null)
            return new("archived", null, null, t.Resolved is { } done ? c.ExecuteScalar<string?>("SELECT json_extract(meta,'$.title') FROM posts WHERE id=@done", new { done }) : null, t.Resolved);
        var ask = c.QueryFirstOrDefault<string?>("SELECT meta FROM posts WHERE thread_id=@rootId AND kind='ask' AND deleted=0 AND json_extract(meta,'$.status')='pending' ORDER BY id DESC LIMIT 1", new { rootId });
        if (ask is not null && (long?)JsonNode.Parse(ask)?["ownerId"] is { } owner)
            return new("waiting", owner, Q.Member(c, owner)?.DisplayName, null, null);
        // a sandbox waiting for its pool, which is offline: "waiting for pool-01"
        if (c.ExecuteScalar<string?>(@"SELECT p.name FROM sandboxes s JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@rootId AND s.state='waiting' AND p.offline_since IS NOT NULL LIMIT 1", new { rootId }) is { } pool)
            return new("waiting", null, pool, null, null);
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@rootId", new { rootId }) > 0) return new("working", null, null, null, null);
        // its pool was removed and nobody has started afresh yet
        if (t.Resolved is null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM sandboxes WHERE thread_id=@rootId AND state='lost'", new { rootId }) > 0) return new("lost", null, null, null, null);
        var agents = c.Query<long>("SELECT agent_id FROM thread_agents WHERE thread_id=@rootId", new { rootId });
        if (agents.Any(a => c.ExecuteScalar<int>(Deliveries.QueuedIn, new { agentId = a, stream = $"thread-{rootId}" }) > 0)
            || c.ExecuteScalar<int>("SELECT COUNT(*) FROM sandboxes WHERE thread_id=@rootId AND state IN ('waiting','starting','resuming')", new { rootId }) > 0)
            return new("starting", null, null, null, null);
        if (t.Resolved is { } post)
            return new("done", null, null, c.ExecuteScalar<string?>("SELECT json_extract(meta,'$.title') FROM posts WHERE id=@post", new { post }), post);
        return null;
    }
}
