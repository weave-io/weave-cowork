namespace CoWork.Server;

/// <summary>
/// Task states (Agents, tasks-from-mentions): where each task stands, one agent's work in one thread. Accepted (it took the work and waits for
/// its next prompt), refused (Give work refused it, and nothing was accepted since), working (a turn is running), waiting (on an ask), done (the
/// thread was resolved), over (the thread was archived: for good, nothing reopens it). Offered is the moment between the mention and Give work's
/// answer; both run in one transaction, so it's never stored.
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
                Move(x, e, "working", "state NOT IN ('refused','over')");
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
            // the thread's end: its agents have left it, and its tasks are over for good (a ThreadReopened moves only done ones)
            case "ThreadArchived":
                x.Execute("UPDATE tasks SET state='over' WHERE thread_id=@t AND state<>'refused'", new { t = ThreadProjection.ThreadOf(e) });
                break;
            case "MessageDelivered" when !e.Bool("system"):
            case "TaskTookReply":
                // a reply stored before Take reply recorded ThreadReopened opened a done thread's tasks again by itself; since, only ThreadReopened does
                if (LogEras.RepliesReopenedInProjections(x, e))
                    x.Execute("UPDATE tasks SET state='accepted' WHERE thread_id=@t AND state='done'", new { t = ThreadProjection.ThreadOf(e) });
                // an agent's reply that a task took is an agent turn (a stored MessageDelivered says chained)
                if (e.Bool("chained") || e.LongOrNull("byAgent") is not null) Turns(x, ThreadProjection.ThreadOf(e), 1, "agent_turns+1");
                break;
            // a person spoke in the thread: the agent turns in a row start again (an imported thread says where it stood). A post a run made (an
            // automation's) isn't a person speaking.
            case "ThreadStarted":
                Turns(x, e.Long("rootId"), e.LongOrNull("agentChain") ?? 0);
                break;
            case "MessagePosted" when e.LongOrNull("threadId") is { } inThread && !e.Data.TryGetProperty("run", out _) && !(e.Data.TryGetProperty("automation", out var auto) && auto.ValueKind == System.Text.Json.JsonValueKind.Object):
                Turns(x, inThread, e.LongOrNull("agentChain") ?? 0);
                break;
        }
    }

    /// <summary>Sets the thread's agent turns to <paramref name="to"/>, or, with <paramref name="update"/>, changes them by that SQL (a new thread starts at <paramref name="to"/>).</summary>
    static void Turns(ProjectionContext x, long thread, long to, string update = "@to") =>
        x.Execute($"INSERT INTO task_threads(thread_id, agent_turns) VALUES (@thread, @to) ON CONFLICT(thread_id) DO UPDATE SET agent_turns={update}", new { thread, to });

    /// <summary>Agent turns in a row in the thread since a person last spoke there (AGENTS.md rule 6: they stop at 3).</summary>
    public static int AgentTurns(IDecisionContext ctx, long threadId) =>
        ctx.Scalar<int?>("SELECT agent_turns FROM task_threads WHERE thread_id=@threadId", new { threadId }) ?? 0;

    static void Move(ProjectionContext x, StoredEvent e, string to, string from)
    {
        if (e.LongOrNull("agentId") is not { } agent) return;
        x.Execute($"UPDATE tasks SET state=@to WHERE thread_id=@t AND agent_id=@agent AND {from}", new { to, t = ThreadProjection.ThreadOf(e), agent });
    }

    /// <summary>Whether the agent has an open task in the thread: accepted, working or waiting on an ask.</summary>
    public static bool IsOpen(IDecisionContext ctx, long threadId, long agentId) =>
        ctx.Scalar<int>("SELECT COUNT(*) FROM tasks WHERE thread_id=@threadId AND agent_id=@agentId AND state IN ('accepted','working','waiting')", new { threadId, agentId }) > 0;
}
