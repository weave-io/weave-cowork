namespace CoWork.Server;

/// <summary>
/// What an agent missed in a thread (Runners): an agent hears only the replies that mention it, so each mention tells it how many replies are new
/// since its last turn there and the post to read after (<see cref="Dispatcher.ThreadSoFar"/>); it reads them itself (AGENTS.md rule 3).
/// Read from the thread's stream, so it holds for threads from before too.
/// </summary>
public static class SinceItsLastTurn
{
    // The agent's last turn in the thread, leaving out this one's own earlier tries (@turn), turns that never reached it (its sandbox couldn't
    // start: no prompt) and the prompts that say nothing about the thread (an ask's answer, an edit), whose missed replies the next mention still counts.
    const string LastTurn = @"SELECT MAX(s.position) FROM events s LEFT JOIN events d ON d.position=s.causation
        WHERE s.stream_id=@stream AND s.type='TurnStarted' AND json_extract(s.data,'$.agentId')=@agent AND s.correlation IS NOT @turn
          AND (d.type IS NOT 'TaskTookReply' OR json_extract(s.data,'$.prompt') IS NOT NULL)
          AND COALESCE(json_extract(d.data,'$.system'),0)=0 AND COALESCE(json_extract(d.data,'$.edit'),0)=0";

    /// <summary>The thread's last post when the agent's last turn there started, or null when it had none. Post ids only go up, so everything
    /// posted since has a higher one.</summary>
    public static long? UpTo(IDecisionContext ctx, long threadId, long agentId, string? turn = null)
    {
        var stream = $"thread-{threadId}";
        if (ctx.Scalar<long?>(LastTurn, new { stream, agent = agentId, turn }) is not { } started) return null;
        return ctx.Scalar<long?>("SELECT MAX(json_extract(data,'$.postId')) FROM events WHERE stream_id=@stream AND position<=@started", new { stream, started }) ?? threadId;
    }

    /// <summary>What to tell the agent with a prompt that is these posts: how many replies by others are new to it, besides them. Null when there
    /// is nothing to tell: the thread is only the post that opens it, or it's a direct message with one person, where the agent gets every reply.</summary>
    public static Dispatcher.ThreadSoFar? Of(IDecisionContext ctx, long threadId, long channelId, long agentId, string? turn, long[] prompt)
    {
        if (Dispatcher.OnlyAgentIn(ctx, channelId) is not null) return null;
        var upTo = UpTo(ctx, threadId, agentId, turn);
        var replies = ctx.Query<(long Id, long Author)>("SELECT id, author_id FROM posts WHERE thread_id=@threadId AND deleted=0 AND kind IN " + SideConversations.ReadKinds, new { threadId }).ToList();
        if (replies.Count == 0) return null;
        return new Dispatcher.ThreadSoFar(upTo, replies.Count(r => r.Id > (upTo ?? 0) && r.Author != agentId && !prompt.Contains(r.Id)));
    }
}
