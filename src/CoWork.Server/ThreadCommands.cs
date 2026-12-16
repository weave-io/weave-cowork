namespace CoWork.Server;

/// <summary>
/// Conversation's commands Open thread and Add to thread (tasks-from-mentions), which a task sends when it's accepted: two facts in the thread's
/// stream, ThreadStarted (the post now has a thread) and AgentJoinedThread (the agent takes part); and Reopen thread, which new work for a done
/// thread sends (a reply a task took, an edit an agent was told about): ThreadReopened. Each records its fact only once.
/// </summary>
public static class ThreadCommands
{
    /// <summary>Open thread: ThreadStarted on the root post, unless it has a thread already.</summary>
    public static void OpenThread(IDecisionContext ctx, Batch batch, long root, long channelId, long? startedBy, int? causedByIndex = null)
    {
        if (batch.Knows($"thread-{root} started") || ctx.Scalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }) > 0) return;
        var body = batch.Posts.TryGetValue(root, out var posted) ? posted : ctx.Scalar<string>("SELECT body FROM posts WHERE id=@root", new { root }) ?? "";
        batch.Add(new NewEvent($"thread-{root}", "ThreadStarted", new { rootId = root, channelId, startedBy, slug = Projects.Slug(body, root) }, null, startedBy, CausedByIndex: causedByIndex));
        batch.Note($"thread-{root} started");
    }

    /// <summary>Add to thread: AgentJoinedThread, unless the agent is in the thread already.</summary>
    public static void AddToThread(IDecisionContext ctx, Batch batch, long thread, long agentId, long? ownerId, long? behalf, int? causedByIndex = null)
    {
        if (batch.Knows($"thread-{thread} has {agentId}")
            || ctx.Scalar<int>("SELECT COUNT(*) FROM thread_agents WHERE thread_id=@thread AND agent_id=@agentId", new { thread, agentId }) > 0) return;
        batch.Add(new NewEvent($"thread-{thread}", "AgentJoinedThread", new { agentId, ownerId }, null, behalf, CausedByIndex: causedByIndex));
        batch.Note($"thread-{thread} has {agentId}");
    }

    /// <summary>Reopen thread: ThreadReopened, when the thread is done, by <paramref name="by"/> (whoever's reply or edit reopened it). Only this
    /// reopens a thread: the projections no longer reopen it on a reply (see <see cref="LogEras"/> for replies stored before).</summary>
    public static void ReopenThread(IDecisionContext ctx, Batch batch, long thread, long? by, int? causedByIndex = null)
    {
        if (batch.Knows($"thread-{thread} reopened") || ctx.Scalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@thread", new { thread }) is null) return;
        batch.Add(new NewEvent($"thread-{thread}", "ThreadReopened", new { threadId = thread }, by, CausedByIndex: causedByIndex));
        batch.Note($"thread-{thread} reopened");
    }
}
