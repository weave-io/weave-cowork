namespace CoWork.Server;

/// <summary>A thread's outcome (ThreadResolved): what was found or done, how long it took, what it used and what became of its branch. An agent
/// resolves its thread with cowork_resolve_thread; whoever answers for it can resolve it with a ✅ on its answer (Signals).</summary>
public static class Outcomes
{
    /// <summary>The ThreadResolved event for thread <paramref name="t"/> and the agent whose work it was, with the id of its outcome post.
    /// <paramref name="signal"/>: the ✅ that resolved it, when a person did (emoji, who, on which post).</summary>
    public static (NewEvent Event, long PostId) Resolved(IDecisionContext ctx, long t, long agentId, string title, string summary, long actorId, long? behalf, string? correlation,
        object? signal = null)
    {
        var channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t });
        var started = ctx.Scalar<long>("SELECT created_at FROM posts WHERE id=@t", new { t });
        var usage = ctx.Query<(long Tokens, double? Cost, long Calls)>("SELECT COALESCE(SUM(prompt_tokens+completion_tokens),0), SUM(cost), COALESCE(SUM(calls),0) FROM model_usage WHERE thread_id=@t", new { t }).First();
        var stream = $"thread-{t}";
        var tools = ctx.Scalar<int>("SELECT COUNT(*) FROM events WHERE stream_id=@stream AND type='ToolCallStarted'", new { stream });
        var asks = ctx.Scalar<int>("SELECT COUNT(*) FROM events WHERE stream_id=@stream AND type IN ('PermissionRequested','EgressRefused')", new { stream });
        var place = ctx.Query<(string? Branch, string? Place, string? Host)>("SELECT branch, place, host FROM thread_agents WHERE thread_id=@t AND agent_id=@a", new { t, a = agentId }).FirstOrDefault();
        var sandbox = ctx.Query<(long Id, string? Pool, string? Branch)>("SELECT s.id, p.name, s.branch FROM sandboxes s LEFT JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@t AND s.agent_id=@a", new { t, a = agentId }).FirstOrDefault();
        var project = ctx.Scalar<long?>("SELECT project_id FROM channels WHERE id=@channelId", new { channelId });
        var caps = project is { } pj ? ctx.Query<(long? Tokens, double? Usd)>("SELECT thread_tokens, thread_usd FROM budgets WHERE project_id=@pj", new { pj }).FirstOrDefault() : default;
        var postId = ctx.NextId("posts");
        var branch = sandbox.Id != 0 ? sandbox.Branch ?? place.Branch : place.Branch;
        return (new NewEvent(stream, "ThreadResolved", new
        {
            agentId, postId, channelId, title, summary, startedBy = ctx.Scalar<long>("SELECT started_by FROM threads WHERE root_id=@t", new { t }),
            elapsedMs = Db.Now() - started, tokens = usage.Tokens, cost = usage.Cost, calls = usage.Calls, capTokens = caps.Tokens, capUsd = caps.Usd, toolCalls = tools, asks,
            branch = branch is null ? null : new { name = branch, state = sandbox.Id != 0 ? "volume" : place.Place ?? "worktree", host = sandbox.Id != 0 ? sandbox.Pool : place.Host },
            sandbox = sandbox.Id == 0 ? null : new { id = sandbox.Id, pool = sandbox.Pool },
            signal,
        }, actorId, behalf, correlation), postId);
    }
}
