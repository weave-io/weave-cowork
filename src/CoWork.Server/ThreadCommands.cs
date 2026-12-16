namespace CoWork.Server;

/// <summary>
/// Conversation's commands Open thread and Add to thread (tasks-from-mentions), which a task sends when it's accepted: two facts in the thread's
/// stream, ThreadStarted (the post now has a thread) and AgentJoinedThread (the agent takes part); and Reopen thread, which new work for a done
/// thread sends (a reply a task took, an edit an agent was told about): ThreadReopened. Each records its fact only once. And Archive thread (thread
/// archive): ThreadArchived, a thread's end; an archived thread takes no more posts and never reopens, but a new thread may continue it.
/// </summary>
public static class ThreadCommands
{
    /// <summary>Open thread: ThreadStarted on the root post, unless it has a thread already. A thread that continues an archived one
    /// (<paramref name="continues"/>, Continue in a new thread) says so, and works on that thread's branch: its slug is the archived thread's.</summary>
    public static void OpenThread(IDecisionContext ctx, Batch batch, long root, long channelId, long? startedBy, int? causedByIndex = null, long? continues = null)
    {
        if (batch.Knows($"thread-{root} started") || ctx.Scalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }) > 0) return;
        var body = batch.Posts.TryGetValue(root, out var posted) ? posted : ctx.Scalar<string>("SELECT body FROM posts WHERE id=@root", new { root }) ?? "";
        var slug = Projects.Slug(body, root);
        object started = continues is { } from
            ? new { rootId = root, channelId, startedBy, slug = ctx.Scalar<string?>("SELECT slug FROM threads WHERE root_id=@from", new { from }) ?? slug, continues = from }
            : new { rootId = root, channelId, startedBy, slug };
        batch.Add(new NewEvent($"thread-{root}", "ThreadStarted", started, null, startedBy, CausedByIndex: causedByIndex));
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
        if (batch.Knows($"thread-{thread} reopened") || IsArchived(ctx, thread) || ctx.Scalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@thread", new { thread }) is null) return;
        batch.Add(new NewEvent($"thread-{thread}", "ThreadReopened", new { threadId = thread }, by, CausedByIndex: causedByIndex));
        batch.Note($"thread-{thread} reopened");
    }

    /// <summary>Whether the thread is archived: its end, after which nothing is posted in it and it never reopens.</summary>
    public static bool IsArchived(IDecisionContext ctx, long thread) =>
        ctx.Scalar<long?>("SELECT archived_at FROM threads WHERE root_id=@thread", new { thread }) is not null;

    /// <summary>Why Archive thread refused: the caller may not archive it, a turn runs or an ask waits in it, or it's archived already.</summary>
    public enum ArchiveRefusal { MayNot, Busy, ArchivedAlready }

    /// <summary>Who may archive a thread: whoever started it, whoever answers for one of its agents (<see cref="Dispatcher.Answerers"/>: a
    /// personal agent's owner; a team agent's starter and leads), or a lead of its channel's project. Agents never do.</summary>
    public static bool MayArchive(IDecisionContext ctx, long thread, long me)
    {
        var t = ctx.Query<(long StartedBy, long ChannelId)>("SELECT started_by, channel_id FROM threads WHERE root_id=@thread", new { thread }).FirstOrDefault();
        if (t.ChannelId == 0 || ctx.Scalar<string?>("SELECT kind FROM members WHERE id=@me AND removed=0", new { me }) != "person") return false;
        if (t.StartedBy == me) return true;
        if (ctx.Scalar<int>(@"SELECT COUNT(*) FROM project_members pm JOIN channels ch ON ch.project_id=pm.project_id
            WHERE ch.id=@ch AND pm.member_id=@me AND pm.role='lead'", new { ch = t.ChannelId, me }) > 0) return true;
        foreach (var (agent, owner) in ctx.Query<(long Agent, long Owner)>("SELECT ta.agent_id, a.owner_id FROM thread_agents ta JOIN agents a ON a.member_id=ta.agent_id WHERE ta.thread_id=@thread", new { thread }))
        {
            var (answerer, leads) = Dispatcher.Answerers(ctx, agent, thread, owner);
            if (answerer == me || leads.Contains(me)) return true;
        }
        return false;
    }

    /// <summary>Archive thread: ThreadArchived in thread-{root}, by <paramref name="by"/> (null: CoWork, for the timers), saying why ("person";
    /// the timers' "done" and "quiet") and, for a timer, after how long (<paramref name="afterSeconds"/>: the rule's time). Refused for anyone who
    /// may not, while a turn runs or an ask waits, and when it's archived already.</summary>
    public static ArchiveRefusal? ArchiveThread(IDecisionContext ctx, Batch batch, long thread, long? by, string why, long? afterSeconds = null)
    {
        if (by is { } person && !MayArchive(ctx, thread, person)) return ArchiveRefusal.MayNot;
        if (batch.Knows($"thread-{thread} archived") || IsArchived(ctx, thread)) return ArchiveRefusal.ArchivedAlready;
        if (ctx.Scalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@thread", new { thread }) > 0
            || ctx.Scalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@thread AND kind='ask' AND deleted=0 AND json_extract(meta,'$.status')='pending'", new { thread }) > 0)
            return ArchiveRefusal.Busy;
        var channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@thread", new { thread });
        batch.Add(new NewEvent($"thread-{thread}", "ThreadArchived",
            afterSeconds is { } after ? new { threadId = thread, channelId, why, after } : new { threadId = thread, channelId, why }, by));
        batch.Note($"thread-{thread} archived");
        return null;
    }
}

/// <summary>A post or an edit in an archived thread: nobody posts in it (thread archive, decision 6). Thrown from inside the decision, so nothing
/// is appended; the API answers 409 {archived: true}.</summary>
public sealed class ThreadArchivedException(long thread) : Exception($"Thread {thread} is archived.")
{
    public long Thread { get; } = thread;
}
