namespace CoWork.Server;

/// <summary>
/// Who can talk to it (Agents; memory, slice 2): for one agent in one thread, the people whose posts can reach its harness session, directly or
/// through another agent in the thread (an agent takes another's replies, so whoever can talk to that one reaches this one too). Privacy rests on
/// it: anyone who can talk to an agent can ask it what it was told, so a memory is loaded only where every one of them may see it.
/// <list type="bullet">
/// <item>A direct message (a channel of kind direct): its people, who never change. It is <see cref="Talkers.Fixed"/>.</item>
/// <item>Any other channel: for each agent in the thread, the people who may see the channel and whose replies its task takes (its grant in the
/// channel's project: "owner" is its owner only, "members" the project's people and its owner; no grant, anyone who sees the channel).</item>
/// </list>
/// Read from Identity's and Projects' views (people, channel members, project members) and Agents' own (work grants), when a harness session
/// starts; nothing is stored. Who can talk to a shared thread can grow after it started (someone joins the channel): that's why a shared thread
/// only ever loads memories its people may all see by layer, or that their owner marked fine in shared threads.
/// </summary>
public static class WhoCanTalk
{
    /// <summary>The people, and whether they are fixed: a direct message's members never change, so only there may a person's whole memory go in.</summary>
    public sealed record Talkers(IReadOnlySet<long> People, bool Fixed)
    {
        /// <summary>Whether <paramref name="person"/> is the only one who can talk to it, for good.</summary>
        public bool OnlyAndForGood(long person) => Fixed && People.Count == 1 && People.Contains(person);
    }

    public static Talkers For(IDecisionContext ctx, long threadId, long agentId)
    {
        var ch = ctx.Query<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId }).FirstOrDefault();
        if (ch is null) return new(new HashSet<long>(), false);
        if (ch.Kind == "direct")
            return new(ctx.Query<long>(@"SELECT cm.member_id FROM channel_members cm JOIN people pe ON pe.member_id=cm.member_id JOIN members m ON m.id=cm.member_id
                WHERE cm.channel_id=@id AND m.removed=0", new { id = ch.Id }).ToHashSet(), true);
        var seers = ctx.Query<long>(@"SELECT px.member_id FROM people px JOIN members mx ON mx.id=px.member_id, channels ch
            WHERE ch.id=@channel AND mx.removed=0 AND " + Access.SeesChannel.Replace("@m", "px.member_id"), new { channel = ch.Id }).ToHashSet();
        var agents = ctx.Query<long>("SELECT agent_id FROM thread_agents WHERE thread_id=@threadId", new { threadId }).Append(agentId).Distinct();
        var people = new HashSet<long>();
        foreach (var agent in agents)
        {
            var owner = ctx.Scalar<long?>("SELECT owner_id FROM agents WHERE member_id=@agent", new { agent });
            var grant = ch.ProjectId is { } project ? WhoAgentsTakeWorkFrom.Grant(ctx, project, agent) : null;
            IEnumerable<long> reach = grant switch
            {
                "owner" => owner is { } o ? [o] : [],
                "members" => ctx.Query<long>("SELECT person_id FROM work_grant_people WHERE project_id=@project", new { project = ch.ProjectId }).Concat(owner is { } o ? [o] : []),
                _ => seers,
            };
            people.UnionWith(reach.Where(seers.Contains));
        }
        return new(people, false);
    }

    /// <summary>Whether everyone in <paramref name="people"/> may see the channel.</summary>
    public static bool AllSeeChannel(IDecisionContext ctx, IEnumerable<long> people, long channelId) =>
        people.All(p => ctx.Scalar<int>("SELECT COUNT(*) FROM channels ch WHERE ch.id=@channelId AND " + Access.SeesChannel, new { channelId, m = p }) > 0);

    /// <summary>Whether everyone in <paramref name="people"/> may see Lumen Labs' memory: every person of the server who hasn't left.</summary>
    public static bool AllSeeServer(IDecisionContext ctx, IEnumerable<long> people) =>
        people.All(p => ctx.Scalar<int>("SELECT COUNT(*) FROM people pe JOIN members m ON m.id=pe.member_id WHERE pe.member_id=@p AND m.removed=0", new { p }) > 0);

    /// <summary>Whether everyone in <paramref name="people"/> may see the project (its people and admins), and so its memory.</summary>
    public static bool AllSeeProject(IDecisionContext ctx, IEnumerable<long> people, long projectId) =>
        people.All(p => ctx.Scalar<int>(@"SELECT COUNT(*) FROM people pe JOIN members m ON m.id=pe.member_id WHERE pe.member_id=@p AND m.removed=0
            AND (pe.role='admin' OR pe.member_id IN (SELECT member_id FROM project_members WHERE project_id=@projectId))", new { p, projectId }) > 0);

    /// <summary>Whether everyone in <paramref name="people"/> may see the agent's own memory: its owner, admins, and the people of projects it's
    /// enabled in (as Settings shows the agent).</summary>
    public static bool AllSeeAgent(IDecisionContext ctx, IEnumerable<long> people, long agentId) =>
        people.All(p => ctx.Scalar<int>(@"SELECT COUNT(*) FROM people pe JOIN members m ON m.id=pe.member_id WHERE pe.member_id=@p AND m.removed=0
            AND (pe.role='admin' OR pe.member_id=(SELECT owner_id FROM agents WHERE member_id=@agentId)
                 OR pe.member_id IN (SELECT pm.member_id FROM project_agents pa JOIN project_members pm ON pm.project_id=pa.project_id WHERE pa.agent_id=@agentId))",
            new { p, agentId }) > 0);
}
