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
