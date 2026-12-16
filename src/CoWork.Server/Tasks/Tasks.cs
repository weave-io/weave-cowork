using CoWork.Contracts;

namespace CoWork.Server;

/// <summary>
/// The events one decision is producing, so a command run inline after another in the same transaction (the mention policy, Give work, Open
/// thread) sees what the earlier ones decided: the tables only follow once the whole batch is stored.
/// </summary>
public sealed class Batch
{
    public List<NewEvent> Events { get; } = new();
    private readonly HashSet<string> _facts = new();

    /// <summary>Adds the event and returns its index in the batch (for <see cref="NewEvent.CausedByIndex"/>).</summary>
    public int Add(NewEvent e) { Events.Add(e); return Events.Count - 1; }
    public void Note(string fact) => _facts.Add(fact);
    public bool Knows(string fact) => _facts.Contains(fact);

    /// <summary>The posts this batch posts, by id, with their text (a thread opened on one names itself from it).</summary>
    public Dictionary<long, string> Posts { get; } = new();

    private readonly Dictionary<string, int> _counts = new();
    public int Count(string what) => _counts.GetValueOrDefault(what);
    public void CountOne(string what) => _counts[what] = Count(what) + 1;
}

/// <summary>
/// Tasks (Agents, tasks-from-mentions): a task is one agent's work in one thread, from the work that gives it until the thread is resolved, with
/// its events in <c>task-{thread}-{agent}</c>. <see cref="GiveWork"/> decides whether the agent takes it; the task state machine
/// (<see cref="Start"/>) then asks Conversation to open the thread and add the agent.
/// </summary>
public static class Tasks
{
    public static string Stream(long threadId, long agentId) => $"task-{threadId}-{agentId}";

    /// <summary>Give work: may the agent take this work, for this person? Decided from Agents' own views: the agent, whether it has a runner, and its
    /// grant in the project (<see cref="WhoAgentsTakeWorkFrom"/>). Records TaskAccepted (unless the task is already open) or WorkRefused with why.
    /// <paramref name="causedByIndex"/>: the event in this batch that caused it, when the cause isn't stored yet (a post being posted).
    /// <paramref name="askedBy"/>: the agent that mentioned it, when an agent did, and <paramref name="askedInTurn"/> the turn it said it in.
    /// An accepted task takes the post that gave it the work as its first prompt (<see cref="TakeReply"/>).</summary>
    public static WorkGiven GiveWork(IDecisionContext ctx, Batch batch, GiveWork cmd, int? causedByIndex = null, long? askedBy = null, string? askedInTurn = null)
    {
        var agent = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@id AND m.kind='agent'", new { id = cmd.AgentId }).FirstOrDefault();
        if (agent is null || agent.Removed) return new WorkGiven(cmd.AgentId, cmd.ThreadId, WorkRefusal.NoAgent);
        var stream = Stream(cmd.ThreadId, agent.Id);
        long? behalf = cmd.For == 0 ? null : cmd.For;
        var refused = Refusal(ctx, agent, cmd.ProjectId, behalf, cmd.Direct ? cmd.ChannelId : null, cmd.ForTheProject);
        if (refused is { } why)
        {
            var reason = why.ToString().ToLowerInvariant();
            batch.Add(new NewEvent(stream, "WorkRefused", new
            {
                agentId = agent.Id, ownerId = agent.OwnerId, threadId = cmd.ThreadId, channelId = cmd.ChannelId, projectId = cmd.ProjectId, askedIn = cmd.PostId,
                reason, grant = why is WorkRefusal.Owner or WorkRefusal.Members ? reason : null, askedBy, run = cmd.Cause.Run,
            }, agent.Id, behalf, Causation: cmd.Cause.Event, CausedByIndex: causedByIndex));
            return new WorkGiven(agent.Id, cmd.ThreadId, why);
        }
        if (batch.Knows($"{stream} open") || TaskStates.IsOpen(ctx, cmd.ThreadId, agent.Id)) return new WorkGiven(agent.Id, cmd.ThreadId, null);
        var accepted = batch.Add(new NewEvent(stream, "TaskAccepted", new
        {
            agentId = agent.Id, ownerId = agent.OwnerId, threadId = cmd.ThreadId, channelId = cmd.ChannelId, projectId = cmd.ProjectId, postId = cmd.PostId, askedBy, run = cmd.Cause.Run,
        }, agent.Id, behalf, Causation: cmd.Cause.Event, CausedByIndex: causedByIndex));
        batch.Note($"{stream} open");
        Start(ctx, batch, agent, cmd, behalf, accepted, askedBy, askedInTurn);
        return new WorkGiven(agent.Id, cmd.ThreadId, null);
    }

    /// <summary>Why the agent won't take work for this person in this project, or null if it will. A personal agent needs a runner. Only a project
    /// has a grant: "owner" (its owner only) or "members" (the project's people, and its owner); an agent that isn't in the project (its owner
    /// brought it into the channel by hand) takes work from anyone who may post there. In a direct or group message (<paramref name="direct"/>, its
    /// channel) a personal agent takes work only from its owner and whoever its owner let in there (DirectAgentAllowed), whatever its grant. Work
    /// CoWork gives on the project's behalf (<paramref name="forTheProject"/>, for no person: a filing round) an agent enabled in it takes.</summary>
    public static WorkRefusal? Refusal(IDecisionContext ctx, MemberRow agent, long? projectId, long? personId, long? direct = null, bool forTheProject = false)
    {
        if (!agent.IsTeamAgent && ctx.Scalar<int>("SELECT COUNT(*) FROM work_runners WHERE agent_id=@a", new { a = agent.Id }) == 0) return WorkRefusal.Runner;
        if (direct is { } dm && !agent.IsTeamAgent && agent.OwnerId is { } owner)
            return personId == owner || ctx.Scalar<int>("SELECT COUNT(*) FROM direct_allowed WHERE channel_id=@dm AND agent_id=@a AND person_id=@personId",
                new { dm, a = agent.Id, personId }) > 0 ? null : WorkRefusal.Direct;
        if (projectId is not { } project) return null;
        var grant = WhoAgentsTakeWorkFrom.Grant(ctx, project, agent.Id);
        if (grant is null || personId == agent.OwnerId) return null;
        if (forTheProject && personId is null) return null;
        if (grant == "owner") return WorkRefusal.Owner;
        return personId is { } person && WhoAgentsTakeWorkFrom.InProject(ctx, project, person) ? null : WorkRefusal.Members;
    }

    /// <summary>The task state machine, for an accepted task: it asks Conversation to open the thread on the post (if it has none yet) and to add the
    /// agent to it (if it isn't in it yet), and the post that gave the work is the task's first prompt.</summary>
    static void Start(IDecisionContext ctx, Batch batch, MemberRow agent, GiveWork cmd, long? behalf, int accepted, long? askedBy, string? askedInTurn)
    {
        ThreadCommands.OpenThread(ctx, batch, cmd.ThreadId, cmd.ChannelId, startedBy: behalf, causedByIndex: accepted);
        ThreadCommands.AddToThread(ctx, batch, cmd.ThreadId, agent.Id, agent.OwnerId, behalf, causedByIndex: accepted);
        TakeReply(ctx, batch, new TakeReply(agent.Id, cmd.ThreadId, cmd.PostId, cmd.ProjectId, cmd.For, cmd.Cause, askedBy, askedInTurn, ForTheProject: cmd.ForTheProject), causedByIndex: accepted);
    }

    /// <summary>Take reply: does the agent's task take this post as a prompt? It takes work from whom the post is on behalf of (its grant, as Give
    /// work decides), and an agent's reply only under 3 agent turns in a row without a person. Records TaskTookReply (a turn id of its own, the
    /// prompt's; the post it points at, never a copy of its text) or ReplyNotTaken with why; a reply it takes in a done thread reopens the thread
    /// (Reopen thread). Returns why not, or null when it took it.</summary>
    public static ReplyRefusal? TakeReply(IDecisionContext ctx, Batch batch, TakeReply cmd, int? causedByIndex = null)
    {
        var stream = Stream(cmd.ThreadId, cmd.AgentId);
        if (batch.Knows($"{stream} took {cmd.PostId}")) return null;
        var agent = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@id AND m.kind='agent'", new { id = cmd.AgentId }).FirstOrDefault();
        if (agent is null || agent.Removed) return ReplyRefusal.Runner;
        long? behalf = cmd.From == 0 ? null : cmd.From;
        var why = Refusal(ctx, agent, cmd.ProjectId, behalf, cmd.Direct, cmd.ForTheProject) switch
        {
            WorkRefusal.Owner => ReplyRefusal.Owner,
            WorkRefusal.Direct => ReplyRefusal.Direct,
            WorkRefusal.Members => ReplyRefusal.Members,
            WorkRefusal.Runner => ReplyRefusal.Runner,
            _ => (ReplyRefusal?)null,
        };
        var turns = $"thread-{cmd.ThreadId} agent turns";
        if (why is null && cmd.ByAgent is not null && TaskStates.AgentTurns(ctx, cmd.ThreadId) + batch.Count(turns) >= 3) why = ReplyRefusal.Turns;      // AGENTS.md rule 6
        if (why is { } not)
        {
            batch.Add(new NewEvent(stream, "ReplyNotTaken", new { threadId = cmd.ThreadId, agentId = agent.Id, postId = cmd.PostId, reason = not.ToString().ToLowerInvariant(), byAgent = cmd.ByAgent },
                agent.Id, behalf, Causation: cmd.Cause.Event, CausedByIndex: causedByIndex));
            return not;
        }
        var took = batch.Add(new NewEvent(stream, "TaskTookReply", new { threadId = cmd.ThreadId, agentId = agent.Id, postId = cmd.PostId, byAgent = cmd.ByAgent, turn = cmd.Turn, run = cmd.Cause.Run },
            agent.Id, behalf, "t-" + Guid.NewGuid().ToString("N")[..12], cmd.Cause.Event, causedByIndex));
        batch.Note($"{stream} took {cmd.PostId}");
        ThreadCommands.ReopenThread(ctx, batch, cmd.ThreadId, behalf, causedByIndex: took);      // new work for a done thread opens it again
        if (cmd.ByAgent is not null) batch.CountOne(turns);
        return null;
    }
}
