using Dapper;
using CoWork.Contracts;

namespace CoWork.Server;

/// <summary>
/// Access's commands (Connections; docs/architecture/event-model/access-on-demand.html). Access is one task's permission to use one resource,
/// read or write, through one connection, until the task ends; a task is one agent's work in one thread, so its events are in
/// <c>access-{thread}-{agent}</c>.
/// <list type="bullet">
/// <item>Request access: AccessRequested, then at once AccessGranted for the project's standing access, AccessRefused when no connection
/// reaches the resource, or else the ask (Access asks, run inline: the Ask contract's PermissionRequested on the thread's stream). A resource is
/// a repository on a git host, or a tool's (a Linear team: the tool gateway asks for one when a call needs it).</item>
/// <item>Decide access (from Access decisions, an answered ask): AccessGranted, for the task or, a lead's choice, for the project (which adds
/// the repository or the tool to the project: Projects' WorkspaceAdded, ProjectToolAdded or ProjectToolWritesChanged), or AccessRefused; and
/// the agent is told, in a message.</item>
/// <item>End access (from Access ends: the thread was resolved, or the connection removed): AccessEnded.</item>
/// </list>
/// </summary>
public sealed class TaskAccess(Db db, IEventStore store, ConnectionKinds kinds, ConnectionReach reach, ILogger<TaskAccess> log)
{
    /// <summary>What a request came to: granted, asking (whom), or refused (why), in words for the agent.</summary>
    public sealed record Outcome(string State, string Text, string? Answerer = null, long? ConnectionId = null, string? Resource = null)
    {
        public bool Granted => State == "granted";
    }

    public static string LevelWord(string level) => level == "write" ? "write" : "read";
    static bool Covers(string granted, string asked) => granted == "write" || asked == "read";
    static string Possessive(string name) => name.EndsWith('s') ? name + "'" : name + "'s";

    /// <summary>The connection a resource is reached through: its row and kind, the resource as the kind names it, and the address agents clone.</summary>
    public sealed record Reached(ConnectionRow Connection, IConnectionKind Kind, Resource Resource)
    {
        public string CloneUrl => $"https://{Kind.GitHost}/{Resource.Id}";
        public bool IsTool => Kind is IToolKind;
        /// <summary>How people read it: lumen-labs/checkout-app, or Linear · Checkout team.</summary>
        public string Label => Labelled(Kind, Resource.Id, Resource.Name);
    }

    /// <summary>A resource as people read it: a repository by its id, a tool's by its kind and name (Linear · Checkout team, Linear ·
    /// account-wide).</summary>
    public static string Labelled(IConnectionKind? kind, string resource, string? name) =>
        kind is IToolKind tool && (name is not null || resource == Resource.AccountWideId) ? $"{kind.Name} · {tool.Named(resource, name)}" : resource;

    /// <summary>Which live connection reaches the resource (<c>lumen-labs/checkout-app</c>, or its address), asking each candidate's kind what
    /// it reaches. Null with a reason when none does or one couldn't be asked.</summary>
    public async Task<(Reached? Reached, string? Unreachable, string? CouldNotAsk)> Find(string resource, CancellationToken ct)
    {
        // a tool's resource, as <kind>:<name> (linear:Payments, linear:PAY)
        if (resource.IndexOf(':') is > 0 and var colon && !resource.Contains("://") && kinds.Find(resource[..colon].Trim()) is IToolKind tool)
            return await FindTool(tool, resource[(colon + 1)..].Trim(), ct);
        var address = GitAddress.Parse(resource);
        var path = address?.Path ?? resource.Trim().Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        var owner = path.Contains('/') ? path[..path.IndexOf('/')] : path;
        List<ConnectionRow> live;
        using (var c = db.Open()) live = ConnectionKinds.Live(c);
        string? couldNotAsk = null;
        foreach (var con in live)
        {
            if (kinds.Find(con.Kind) is not { GitHost: not null } kind) continue;
            if (address is not null && !string.Equals(address.Host, kind.GitHost, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(owner, con.Account, StringComparison.OrdinalIgnoreCase)) continue;
            IReadOnlyList<Resource>? list; string? error;
            using (var c = db.Open()) (list, error) = await reach.Get(c, kind, con, ct);
            if (list is null) { couldNotAsk = $"CoWork couldn't ask {kind.Name} what {con.Account} reaches ({error})."; continue; }
            if (list.FirstOrDefault(r => string.Equals(r.Id, path, StringComparison.OrdinalIgnoreCase)) is { } found) return (new Reached(con, kind, found), null, null);
        }
        if (couldNotAsk is not null) return (null, null, couldNotAsk);
        var names = live.Select(l => kinds.Find(l.Kind) is { } k ? $"{l.Account} on {k.Name}" : null).OfType<string>().ToList();
        return (null, names.Count == 0
            ? $"No connection reaches {path}: this server has none yet. An admin connects the company's repositories in Connections."
            : $"No connection reaches {path}. The company's connections reach {Projects.List(names)}; an admin can connect another in Connections.", null);
    }

    /// <summary>Which of the tool connections of <paramref name="kind"/> reaches the resource it names <paramref name="named"/> (a team's key,
    /// name or id).</summary>
    async Task<(Reached? Reached, string? Unreachable, string? CouldNotAsk)> FindTool(IToolKind kind, string named, CancellationToken ct)
    {
        List<ConnectionRow> live;
        using (var c = db.Open()) live = ConnectionKinds.Live(c).Where(l => string.Equals(l.Kind, kind.Id, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var con in live)
        {
            IReadOnlyList<Resource>? list; string? error;
            using (var c = db.Open()) (list, error) = await reach.Get(c, kind, con, ct);
            if (list is null) return (null, null, $"CoWork couldn't ask {kind.Name} what {con.Account} reaches ({error}).");
            if (kind.Resolve(named, kind.WithAccountWide(list)) is { } found) return (new Reached(con, kind, found), null, null);
        }
        return (null, live.Count == 0 ? $"The company has no {kind.Name} connection: an admin connects it in Connections."
            : $"{string.Join(" and ", live.Select(l => $"{l.Account}'s {kind.Name}"))} reaches no {kind.ResourceNoun.One} {named}.", null);
    }

    /// <summary>Request access, for one task. The git proxy calls it when a fetch or push has no access (cause <c>git</c>); cowork_request_access
    /// when the agent asks (cause <c>tool</c>).</summary>
    public async Task<Outcome> Request(RequestAccess r, CancellationToken ct = default)
    {
        var level = r.Level?.Trim().ToLowerInvariant();
        if (level is not ("read" or "write")) return new("refused", "Say read or write.");
        var why = string.IsNullOrWhiteSpace(r.Why) ? (r.Cause == "git" ? (level == "write" ? "git push" : "git fetch") : "") : r.Why.Trim();
        if (why.Length == 0) return new("refused", "Say why you need it, in a sentence: whoever answers reads it.");
        using (var c = db.Open())
            if (TeamAgentOnly(c, r.AgentId) is { } personal) return new("refused", personal);
        var (found, unreachable, couldNotAsk) = await Find(r.Resource ?? "", ct);
        if (couldNotAsk is not null) return new("refused", couldNotAsk + " Try again in a minute.");
        return Decide(r, level, why, found, unreachable, null);
    }

    /// <summary>Request access for a tool call the tool gateway met without access (cause <c>gateway</c>): <paramref name="title"/> says what the
    /// call would do ("builder wants to comment on LUM-142 in Linear"), <paramref name="why"/> what it would write, if anything.
    /// <paramref name="alwaysAsks"/>: the call's tool asks every task (a connection service's tool declared with <c>asks</c>), so the project's
    /// standing access doesn't count, and the ask can't be allowed for the project.</summary>
    public Outcome RequestForCall(long thread, long agent, Reached found, string level, string why, string title, bool alwaysAsks = false)
    {
        using (var c = db.Open())
            if (TeamAgentOnly(c, agent) is { } personal) return new("refused", personal);
        return Decide(new RequestAccess(thread, agent, found.Resource.Id, level, why, "gateway"), level, why.Trim().Length == 0 ? title : why.Trim(), found, null, title, alwaysAsks);
    }

    Outcome Decide(RequestAccess r, string level, string why, Reached? found, string? unreachable, string? title, bool alwaysAsks = false)
    {
        if (why.Length > 300) why = why[..300] + "…";
        Outcome outcome = new("refused", unreachable ?? "");
        store.Append(ctx =>
        {
            var t = r.ThreadId; var a = r.AgentId;
            var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t, a }).FirstOrDefault();
            var behalf = turn.Behalf ?? ctx.Scalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t });
            var stream = $"access-{t}-{a}";
            var requestId = "access-" + Guid.NewGuid().ToString("N")[..16];
            var requested = (Func<long?, string, NewEvent>)((connection, resource) => new NewEvent(stream, "AccessRequested",
                new { requestId, threadId = t, agentId = a, connectionId = connection, resource, level, why, cause = r.Cause,
                      name = found is { IsTool: true } ? found.Resource.Name : null, key = found is { IsTool: true } ? found.Resource.Key : null }, a, behalf, turn.Turn));
            if (ctx.Scalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@t", new { t }) is not null)
            {
                outcome = new("refused", "This thread is resolved, so its task is over: there's no access to ask for until someone reopens it.");
                return Array.Empty<NewEvent>();
            }
            if (found is null)
            {
                var resource = GitAddress.Parse(r.Resource)?.Path ?? (r.Resource ?? "").Trim();
                outcome = new("refused", unreachable!);
                return new[] { requested(null, resource), new NewEvent(stream, "AccessRefused", new { requestId, threadId = t, agentId = a, resource, level, because = "unreachable", text = unreachable }, a, behalf, turn.Turn, CausedByIndex: 0) };
            }
            var con = found.Connection.Id; var res = found.Resource.Id; var label = found.Label;
            var rows = ctx.Query<AccessRow>("SELECT * FROM task_access WHERE thread_id=@t AND agent_id=@a AND connection_id=@con AND resource=@res AND task_over=0 AND connection_gone=0 ORDER BY requested_at",
                new { t, a, con, res });
            var how = HowToUse(ctx, t, a, found, behalf);
            if (rows.FirstOrDefault(x => x.State == "granted" && Covers(x.Level, level)) is { } has)
            {
                outcome = new("granted", $"{Handle(ctx, a)} already has {has.Level} access to {label} in this task. {how}", null, con, res);
                return Array.Empty<NewEvent>();
            }
            if (rows.FirstOrDefault(x => x.State == "asking" && x.Answer is null && Covers(x.Level, level)) is { } waiting)
            {
                var who = AnswererName(ctx, waiting.AskPostId);
                outcome = new("asking", $"CoWork asked {who} for {waiting.Level} access to {label}; try again once they allow it.", who, con, res);
                return Array.Empty<NewEvent>();
            }
            if (r.Cause is "git" or "gateway" && rows.LastOrDefault(x => x.State == "refused" && x.Because == "denied" && Covers(x.Level, level)) is { } denied)
            {
                var who = Name(ctx, denied.DecidedBy);
                outcome = new("refused", $"{who} denied {level} access to {label} in this task. Ask again with cowork_request_access, saying why, if you still need it.", null, con, res);
                return Array.Empty<NewEvent>();
            }
            var project = ctx.Scalar<long?>("SELECT ch.project_id FROM threads th JOIN channels ch ON ch.id=th.channel_id WHERE th.root_id=@t", new { t });
            var standing = !alwaysAsks && project is not null && (found.IsTool
                ? ctx.Scalar<int>("SELECT COUNT(*) FROM standing_tools WHERE project_id=@project AND connection_id=@con AND resource=@res AND (writes=1 OR @level='read')", new { project, con, res, level }) > 0
                : ctx.Scalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@project AND host=@host AND resource=@res COLLATE NOCASE", new { project, host = found.Kind.GitHost, res }) > 0);
            if (standing)
            {
                outcome = new("granted", $"Granted: {level} access to {label} until this task ends, as the project's own {(found.Resource.IsAccountWide ? "account-wide access" : found.Kind.ResourceNoun.One)}. {how}", null, con, res);
                return new[]
                {
                    requested(con, res),
                    new NewEvent(stream, "AccessGranted", new { requestId, threadId = t, agentId = a, connectionId = con, resource = res, level, because = "standing", scope = "task" }, a, behalf, turn.Turn, CausedByIndex: 0),
                };
            }
            // anything else the company's connection reaches: an ask to whoever answers for the agent (Access asks, inline)
            var handle = Handle(ctx, a);
            var company = ctx.Scalar<string?>("SELECT value FROM settings WHERE key='server_name'") ?? "the company";
            var through = $"{Possessive(company)} {found.Kind.Name}";
            // an account-wide write always asks: it can't be allowed for the project
            var forProject = !alwaysAsks && !(found.Resource.IsAccountWide && level == "write");
            var ask = Asks.Ask(ctx, new Ask(t, a, requestId, title ?? $"{handle} wants to {(found.IsTool ? (level == "write" ? "write to" : "read") : level == "write" ? "push to" : "read")} {label}", why,
                forProject ? [new("task", "Allow for this task", "allow_once"), new("project", "Allow for the project", "allow_always"), new("deny", "Deny", "reject_once")]
                    : [new("task", "Allow for this task", "allow_once"), new("deny", "Deny", "reject_once")],
                About: "access", LeadsOnly: "project",
                Details: new Dictionary<string, object?>
                {
                    ["resource"] = label, ["level"] = level, ["through"] = through, ["requestId"] = requestId,
                    ["what"] = found.Kind is IToolKind tk ? tk.The(found.Resource.Id, found.Resource.Name) : null, ["tool"] = found.IsTool,
                    // a connection service carries it out with its own credential, not as CoWork; a tool that always asks says so
                    ["service"] = (found.Kind as ServiceKind)?.Package.ServiceName, ["alwaysAsks"] = alwaysAsks ? true : null,
                }), behalf, turn.Turn);
            var answerer = Name(ctx, Dispatcher.Answerers(ctx, a, t, ctx.Scalar<long>("SELECT owner_id FROM agents WHERE member_id=@a", new { a })).Answerer);
            outcome = new("asking", $"CoWork asked {answerer} for {level} access to {label}; try again once they allow it.", answerer, con, res);
            return new[] { requested(con, res), ask with { CausedByIndex = 0 } };
        });
        return outcome;
    }

    /// <summary>A personal agent runs on its owner's machine with the git login there: connections are for team agents in sandboxes. Null for a team agent.</summary>
    static string? TeamAgentOnly(Microsoft.Data.Sqlite.SqliteConnection c, long agentId)
    {
        var agent = Q.Member(c, agentId);
        if (agent is null || agent.IsTeamAgent) return null;
        var owner = c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@o", new { o = agent.OwnerId }) ?? "its owner";
        return $"{agent.Handle} runs on {owner}'s machine and uses the git login there. CoWork's connections are for team agents, in sandboxes.";
    }

    /// <summary>How to use the access: the address to clone, the only branch it may push, and whom to name as co-author; for a tool, to call it again.</summary>
    static string HowToUse(IDecisionContext ctx, long thread, long agent, Reached found, long? behalf)
    {
        if (found.IsTool)
            return $"Use {found.Kind.Name}'s tools, as before: CoWork adds the credential on the way out, and a line saying who asked to what you write; there is none to set.";
        var slug = ctx.Scalar<string?>("SELECT slug FROM threads WHERE root_id=@thread", new { thread }) ?? $"thread-{thread}";
        // who asked, by name; the address is made from their handle, never their sign-in's email (personal data stays out of events and outside tools)
        var asker = behalf is { } b ? ctx.Query<(string Name, string Handle)>("SELECT display_name, handle FROM members WHERE id=@b", new { b }).FirstOrDefault() : default;
        var coauthor = asker.Name is null ? "" : $" Name {asker.Name} as co-author in each commit: end its message with the line `Co-authored-by: {asker.Name} <{asker.Handle}@users.cowork.invalid>`.";
        return $"Use plain git: `git clone {found.CloneUrl}`. CoWork adds the credential on the way out; there is none to set. Push only to `{Projects.Branch(slug)}`.{coauthor}";
    }

    static string Handle(IDecisionContext ctx, long agent) => ctx.Scalar<string>("SELECT handle FROM members WHERE id=@agent", new { agent }) ?? "the agent";
    static string Name(IDecisionContext ctx, long? id) => ctx.Scalar<string?>("SELECT display_name FROM members WHERE id=@id", new { id }) ?? "someone";
    static string AnswererName(IDecisionContext ctx, long? post) =>
        Name(ctx, ctx.Scalar<long?>("SELECT json_extract(meta,'$.ownerId') FROM posts WHERE id=@post", new { post }));

    /// <summary>Decide access, for each answered ask not yet decided (Access decisions). Returns the agents to send the news to.</summary>
    public List<long> DecideAnswered()
    {
        var agents = new List<long>();
        List<string> answered;
        using (var c = db.Open()) answered = c.Query<string>("SELECT request_id FROM task_access WHERE state='asking' AND answer IS NOT NULL ORDER BY requested_at").ToList();
        foreach (var id in answered)
            try { if (Decide(id) is { } agent) agents.Add(agent); }
            catch (Exception e) { log.LogWarning(e, "couldn't decide access {Request}", id); }
        return agents.Distinct().ToList();
    }

    long? Decide(string requestId)
    {
        long? told = null;
        store.Append(ctx =>
        {
            told = null;
            var row = ctx.Query<AccessRow>("SELECT * FROM task_access WHERE request_id=@requestId AND state='asking' AND answer IS NOT NULL", new { requestId }).FirstOrDefault();
            if (row is null) return Array.Empty<NewEvent>();
            var stream = $"access-{row.ThreadId}-{row.AgentId}";
            var cause = ctx.Scalar<long?>("SELECT position FROM events WHERE stream_id=@s AND type IN ('PermissionGranted','PermissionDenied') AND json_extract(data,'$.postId')=@post ORDER BY position DESC LIMIT 1",
                new { s = $"thread-{row.ThreadId}", post = row.AskPostId });
            var by = row.AnsweredBy;
            var who = Name(ctx, by);
            var ids = new { requestId, threadId = row.ThreadId, agentId = row.AgentId, connectionId = row.ConnectionId, resource = row.Resource, level = row.Level };
            if (row.TaskOver == 1 || row.ConnectionGone == 1)
                return new[] { new NewEvent(stream, "AccessRefused", new { ids.requestId, ids.threadId, ids.agentId, ids.resource, ids.level, because = "ended",
                    text = row.TaskOver == 1 ? "the task ended before the answer" : "the connection was removed" }, by, row.Behalf, Causation: cause) };
            told = row.AgentId;
            var deliver = (string text) => new NewEvent($"thread-{row.ThreadId}", "MessageDelivered",
                new { agentId = row.AgentId, postId = row.AskPostId, chained = false, system = true, text = $"<cowork-system thread=\"{row.ThreadId}\">{text}</cowork-system>" },
                null, row.Behalf ?? by, "t-" + Guid.NewGuid().ToString("N")[..12], CausedByIndex: 0);
            if (row.Answer == "deny")
                return new[]
                {
                    new NewEvent(stream, "AccessRefused", new { ids.requestId, ids.threadId, ids.agentId, ids.resource, ids.level, because = "denied", text = $"{who} denied it" }, by, row.Behalf, Causation: cause),
                    deliver($"{who} denied {row.Level} access to {Labelled(kinds.Find(ctx.Scalar<string?>("SELECT kind FROM connections WHERE id=@c", new { c = row.ConnectionId })), row.Resource, row.ResourceName)}. Don't try it again in this task; say what you'd do instead, or what you'd need."),
                };
            var scope = row.Answer == "project" ? "project" : "task";
            var evs = new List<NewEvent> { new(stream, "AccessGranted", new { ids.requestId, ids.threadId, ids.agentId, ids.connectionId, ids.resource, ids.level, because = "asked", scope }, by, row.Behalf, Causation: cause) };
            var con = ctx.Query<ConnectionRow>("SELECT * FROM connections WHERE id=@id", new { id = row.ConnectionId }).FirstOrDefault();
            var kind = kinds.Find(con?.Kind);
            var label = Labelled(kind, row.Resource, row.ResourceName);
            if (scope == "project" && kind?.GitHost is { } host
                && ctx.Scalar<long?>("SELECT ch.project_id FROM threads th JOIN channels ch ON ch.id=th.channel_id WHERE th.root_id=@t", new { t = row.ThreadId }) is { } project
                && ctx.Scalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@project AND host=@host AND resource=@res COLLATE NOCASE", new { project, host, res = row.Resource }) == 0)
                // "for the project": the repository joins the project's repositories, its standing access (Projects' own event)
                evs.Add(Projects.RepositoryAdded(ctx, project, row.Resource[(row.Resource.IndexOf('/') + 1)..], $"https://{host}/{row.Resource}", null, by));
            // "for the project", for a tool: the team joins the project's tools (Projects' own events), writes on when write was asked for
            if (scope == "project" && kind is IToolKind && con is not null
                && ctx.Scalar<long?>("SELECT ch.project_id FROM threads th JOIN channels ch ON ch.id=th.channel_id WHERE th.root_id=@t", new { t = row.ThreadId }) is { } toolProject)
            {
                var writes = ctx.Scalar<long?>("SELECT writes FROM standing_tools WHERE project_id=@toolProject AND connection_id=@c AND resource=@r", new { toolProject, c = con.Id, r = row.Resource });
                var mayWrite = row.Level == "write" && row.Resource != Resource.AccountWideId;      // account-wide writes always ask
                if (writes is null) evs.Add(ProjectTools.Added(toolProject, con.Id, new Resource(row.Resource, row.ResourceName ?? row.Resource, null, false, row.ResourceKey), mayWrite, by));
                else if (writes == 0 && mayWrite) evs.Add(ProjectTools.WritesChanged(toolProject, con.Id, row.Resource, true, by));
            }
            var how = kind is null || con is null ? "" : " " + HowToUse(ctx, row.ThreadId, row.AgentId, new Reached(con, kind, new Resource(row.Resource, row.ResourceName ?? row.Resource, null, true, row.ResourceKey)), row.Behalf);
            evs.Add(deliver($"{who} allowed {row.Level} access to {label} {(scope == "project" ? "for the project" : "for this task")}. Try again.{how}"));
            return evs;
        });
        return told;
    }

    /// <summary>End access, for each task that is over or whose connection is gone (Access ends).</summary>
    public void EndWhatIsOver()
    {
        List<(long Thread, long Agent)> tasks;
        using (var c = db.Open())
            tasks = c.Query<(long, long)>("SELECT DISTINCT thread_id, agent_id FROM task_access WHERE state='granted' AND (task_over=1 OR connection_gone=1)").ToList();
        foreach (var (thread, agent) in tasks)
            try { End(thread, agent); }
            catch (Exception e) { log.LogWarning(e, "couldn't end access for thread {Thread}", thread); }
    }

    void End(long thread, long agent) => store.Append(ctx =>
    {
        var rows = ctx.Query<AccessRow>("SELECT * FROM task_access WHERE thread_id=@thread AND agent_id=@agent AND state='granted' AND (task_over=1 OR connection_gone=1)", new { thread, agent }).ToList();
        if (rows.Count == 0) return Array.Empty<NewEvent>();
        var resolved = rows.Any(x => x.TaskOver == 1);
        var resources = rows.Select(x => Labelled(kinds.Find(ctx.Scalar<string?>("SELECT kind FROM connections WHERE id=@c", new { c = x.ConnectionId })), x.Resource, x.ResourceName))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var handle = Handle(ctx, agent);
        var text = resolved ? $"{Possessive(handle)} access ended with the task: {Projects.List(resources)}" : $"{Possessive(handle)} access to {Projects.List(resources)} ended: the connection was removed";
        return new[] { new NewEvent($"access-{thread}-{agent}", "AccessEnded", new
        {
            threadId = thread, agentId = agent, requestIds = rows.Select(x => x.RequestId).ToArray(), resources, because = resolved ? "resolved" : "disconnected",
            postId = ctx.NextId("posts"), channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@thread", new { thread }), text,
        }) };
    });
}

/// <summary>A row of Access per task.</summary>
public sealed class AccessRow
{
    public string RequestId { get; set; } = "";
    public long ThreadId { get; set; }
    public long AgentId { get; set; }
    public long? ConnectionId { get; set; }
    public string Resource { get; set; } = "";
    /// <summary>A tool's resource: its name (Checkout) and key (LUM); null for a repository.</summary>
    public string? ResourceName { get; set; }
    public string? ResourceKey { get; set; }
    public string Level { get; set; } = "read";
    public string? Why { get; set; }
    public string? Cause { get; set; }
    public string State { get; set; } = "";
    public string? Because { get; set; }
    public string? Scope { get; set; }
    public long? AskPostId { get; set; }
    public string? Answer { get; set; }
    public long? AnsweredBy { get; set; }
    public long? DecidedBy { get; set; }
    public long? DecidedAt { get; set; }
    public int TaskOver { get; set; }
    public int ConnectionGone { get; set; }
    public long? Behalf { get; set; }
    public long RequestedAt { get; set; }
    public long? EndedAt { get; set; }
    public string? EndedBecause { get; set; }
}
