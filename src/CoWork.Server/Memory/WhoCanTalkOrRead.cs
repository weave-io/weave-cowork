namespace CoWork.Server;

/// <summary>
/// Who can talk to it or read it (Agents; privacy rule 3): for one agent in one thread, the people who can talk to it (<see cref="WhoCanTalk"/>)
/// and everyone who sees the thread's channel, since everyone who sees the thread reads what the agent writes there. What an agent reads
/// (<see cref="AgentReads"/>) and what its harness session starts with (<see cref="StartsWith"/>) must be seen by all of them, so nobody learns,
/// through an agent's answer, what they couldn't see themselves: an owner-only agent in #checkout-app can't quote its owner's private channel to
/// everyone there. A direct message's people are the same either way, so it stays <see cref="WhoCanTalk.Talkers.Fixed"/>. Read when asked; nothing
/// is stored.
/// </summary>
public static class WhoCanTalkOrRead
{
    public static WhoCanTalk.Talkers For(IDecisionContext ctx, long threadId, long agentId)
    {
        var talkers = WhoCanTalk.For(ctx, threadId, agentId);
        var readers = ctx.Query<long>(@"SELECT px.member_id FROM people px JOIN members mx ON mx.id=px.member_id, channels ch
            WHERE ch.id=(SELECT channel_id FROM threads WHERE root_id=@threadId) AND mx.removed=0 AND " + Access.SeesChannel.Replace("@m", "px.member_id"), new { threadId });
        return new(talkers.People.Union(readers).ToHashSet(), talkers.Fixed);
    }
}
