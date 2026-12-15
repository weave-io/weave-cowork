namespace CoWork.Server;

/// <summary>
/// Task states (Agents, tasks-from-mentions): where each task stands, one agent's work in one thread. Accepted (it took the work and waits for
/// its next prompt), refused (Give work refused it, and nothing was accepted since), working (a turn is running), waiting (on an ask), done (the
/// thread was resolved). Offered is the moment between the mention and Give work's answer; both run in one transaction, so it's never stored.
/// A thread from before tasks (AgentJoinedThread with no TaskAccepted) is read as an accepted task.
/// </summary>
public sealed class TaskStates : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "TaskAccepted":
                x.Execute("INSERT OR REPLACE INTO tasks(thread_id, agent_id, state, for_id, post_id) VALUES (@t,@a,'accepted',@for,@post)",
                    new { t = e.Long("threadId"), a = e.Long("agentId"), @for = e.OnBehalfOf, post = e.Long("postId") });
                break;
            case "AgentJoinedThread":
                x.Execute("INSERT OR IGNORE INTO tasks(thread_id, agent_id, state, for_id, post_id) VALUES (@t,@a,'accepted',@for,@t)",
                    new { t = ThreadProjection.ThreadOf(e), a = e.Long("agentId"), @for = e.OnBehalfOf });
                break;
            case "WorkRefused":
                x.Execute("INSERT OR IGNORE INTO tasks(thread_id, agent_id, state, for_id, post_id) VALUES (@t,@a,'refused',@for,@post)",
                    new { t = e.LongOrNull("threadId") ?? ThreadProjection.ThreadOf(e), a = e.Long("agentId"), @for = e.OnBehalfOf, post = e.LongOrNull("askedIn") });
                break;
            case "TurnStarted":
                Move(x, e, "working", "state<>'refused'");
                break;
            case "PermissionRequested":
                Move(x, e, "waiting", "state='working'");
                break;
            case "PermissionGranted": case "PermissionDenied":
                Move(x, e, "working", "state='waiting'");
                break;
            case "TurnEnded": case "TurnInterrupted":
                Move(x, e, "accepted", "state IN ('working','waiting')");
                break;
            case "TurnFailed" when e.Bool("ended"):
                Move(x, e, "accepted", "state IN ('working','waiting')");
                break;
            case "ThreadResolved":
                x.Execute("UPDATE tasks SET state='done' WHERE thread_id=@t AND state<>'refused'", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "ThreadReopened":
                x.Execute("UPDATE tasks SET state='accepted' WHERE thread_id=@t AND state='done'", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "MessageDelivered" when !e.Bool("system"):
                // new work for a done thread opens it again (as Sandboxes' projection reopens the thread)
                x.Execute("UPDATE tasks SET state='accepted' WHERE thread_id=@t AND state='done'", new { t = ThreadProjection.ThreadOf(e) });
                break;
        }
    }

    static void Move(ProjectionContext x, StoredEvent e, string to, string from)
    {
        if (e.LongOrNull("agentId") is not { } agent) return;
        x.Execute($"UPDATE tasks SET state=@to WHERE thread_id=@t AND agent_id=@agent AND {from}", new { to, t = ThreadProjection.ThreadOf(e), agent });
    }

    /// <summary>Whether the agent has an open task in the thread: accepted, working or waiting on an ask.</summary>
    public static bool IsOpen(IDecisionContext ctx, long threadId, long agentId) =>
        ctx.Scalar<int>("SELECT COUNT(*) FROM tasks WHERE thread_id=@threadId AND agent_id=@agentId AND state IN ('accepted','working','waiting')", new { threadId, agentId }) > 0;
}
