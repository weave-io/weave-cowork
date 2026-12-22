namespace CoWork.Contracts;

// Commands one bounded context sends another inside the server (AGENTS.md: contexts talk through their own contracts). Each is answered by
// events on a stream the receiving context owns.

/// <summary>
/// Any context → Conversation: ask whoever answers for an agent in its thread (a card with buttons; everyone else sees whom it waits for).
/// Conversation decides who answers (a personal agent's owner; for a team agent, whoever started the thread, then a lead), records
/// PermissionRequested on the thread's stream and, when someone answers, PermissionGranted (with the option) or PermissionDenied. The asker
/// reads those answers by <see cref="RequestId"/>; nothing goes to the agent's runner.
/// </summary>
/// <param name="Options">The buttons. An option whose id is <see cref="LeadsOnly"/> may only be chosen by a lead of the thread's project.</param>
/// <param name="About">What asked, stored with the ask (<c>access</c>), so its answer goes back to it and not to a runner.</param>
/// <param name="Details">What the card shows besides its title, stored as it is (for access: the resource, level and connection).</param>
public record Ask(long ThreadId, long AgentId, string RequestId, string Title, string Why, PermissionOption[] Options, string About,
    string? LeadsOnly = null, IReadOnlyDictionary<string, object?>? Details = null);

/// <summary>An agent, or the git proxy for it, → Connections: this task wants this resource at this level. <see cref="Cause"/>: <c>tool</c>
/// (cowork_request_access) or <c>git</c> (the git proxy met a fetch or push it had no access for).</summary>
public record RequestAccess(long ThreadId, long AgentId, string Resource, string Level, string Why, string Cause);

/// <summary>
/// Conversation's mention policy, or an automation, → Agents: Give work (tasks-from-mentions). May <see cref="AgentId"/> take the work that
/// <see cref="PostId"/> asks for, for <see cref="For"/> (the person it works for, who answers its asks)? Agents decides from its own view of who
/// the agent takes work from: whether it has a runner, and its grant in <see cref="ProjectId"/> (its owner only, or the project's people). It
/// records TaskAccepted, or WorkRefused with why, in the task's stream <c>task-{thread}-{agent}</c>, and answers with <see cref="WorkGiven"/>.
/// An accepted task opens the post's thread and adds the agent to it, and the post becomes the agent's first prompt. Give work doesn't check
/// that the agent is in the post's channel: the sender does (the mention policy says MentionUnreachable instead).
/// </summary>
/// <param name="ThreadId">The thread the task is in: the post's thread, or the post itself when it starts one (a thread's id is its root post's).</param>
/// <param name="ChannelId">The post's channel.</param>
/// <param name="ProjectId">The channel's project, or null outside a project (where no grant applies).</param>
/// <param name="Cause">What gave the work: the event (a post's MessagePosted, an agent's TurnEnded), or an outside run (an automation's).</param>
/// <param name="Direct">The post is in a direct or group message, where a personal agent takes work only from its owner and whoever its owner
/// let in there (everyday conversation).</param>
/// <param name="ForTheProject">CoWork gives the work on the project's behalf, for no one person (a filing round, Library): an agent enabled in the
/// project takes it, and nobody started its thread, so the project's leads answer for it.</param>
public record GiveWork(long AgentId, long PostId, long ThreadId, long ChannelId, long? ProjectId, long For, WorkCause Cause, bool Direct = false, bool ForTheProject = false);

/// <summary>What gave a task its work: a stored event's position (it becomes TaskAccepted's causation), and/or the id of a run outside the event
/// log (an automation's run), kept on TaskAccepted or WorkRefused as <c>run</c>.</summary>
public record WorkCause(long? Event = null, string? Run = null);

/// <summary>Why Give work refused (stored as WorkRefused's <c>reason</c>, lower case).</summary>
public enum WorkRefusal
{
    /// <summary>The agent takes work only from its owner in the project, and the work is for someone else.</summary>
    Owner,
    /// <summary>The agent takes work from the project's people, and the person it would be for isn't one.</summary>
    Members,
    /// <summary>A personal agent with no runner enrolled: nothing could run the task.</summary>
    Runner,
    /// <summary>In a direct or group message, a personal agent takes work only from its owner and whoever its owner let in there.</summary>
    Direct,
    /// <summary>No such agent, or it was removed. Nothing is recorded.</summary>
    NoAgent,
    /// <summary>No such post (Conversation's <c>Dispatcher.GiveWork</c>). Nothing is recorded.</summary>
    NoPost,
}

/// <summary>Give work's answer: <see cref="Refused"/> is null when the agent took the task in <see cref="ThreadId"/> (already had it, or
/// TaskAccepted was recorded), else why not.</summary>
public record WorkGiven(long AgentId, long ThreadId, WorkRefusal? Refused)
{
    public bool Accepted => Refused is null;
}

/// <summary>
/// Conversation's mention policy, or a task that was just accepted, → Agents: Take reply (tasks-from-mentions). A post that mentions
/// <see cref="AgentId"/> in a thread where it has a task (or any reply in its direct message with one person, or the post that gave it the task)
/// reaches the agent only if its task takes it: the agent takes work from <see cref="From"/> (its grant), and, for an agent's reply, there haven't
/// been 3 agent turns in a row without a person (AGENTS.md rule 6).
/// Records TaskTookReply (it points at the post, with no copy of its text; Runners wraps it when it sends the prompt) or ReplyNotTaken with why.
/// </summary>
/// <param name="From">The person the reply is on behalf of: its author, or whom the agent that wrote it works for.</param>
/// <param name="ByAgent">The agent that wrote it, for an agent's reply (which counts as an agent turn); null for a person's.</param>
/// <param name="Turn">For an agent's reply, the turn it was said in: the prompt is everything the agent said in that turn.</param>
/// <param name="Direct">The direct or group message the post is in, where a personal agent takes work only from its owner and whoever its owner
/// let in there; null anywhere else.</param>
public record TakeReply(long AgentId, long ThreadId, long PostId, long? ProjectId, long From, WorkCause Cause, long? ByAgent = null, string? Turn = null, long? Direct = null, bool ForTheProject = false);

/// <summary>Why a task didn't take a reply (stored as ReplyNotTaken's <c>reason</c>, lower case).</summary>
public enum ReplyRefusal
{
    /// <summary>The agent takes work only from its owner in the project.</summary>
    Owner,
    /// <summary>The agent takes work from the project's people, and the reply is on behalf of someone else.</summary>
    Members,
    /// <summary>A personal agent with no runner enrolled.</summary>
    Runner,
    /// <summary>3 agent turns in a row without a person in the thread.</summary>
    Turns,
    /// <summary>In a direct or group message, a personal agent takes work only from its owner and whoever its owner let in there.</summary>
    Direct,
}
