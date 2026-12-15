using System.Text;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// Two CoWork tools for access (Connections): <c>cowork_find_resources</c> says what the company's connections reach that this task may use
/// or ask for (a query: no events), and <c>cowork_request_access</c> sends Request access for this task. Plain git needs neither: a clone or a
/// push through the git proxy asks by itself when the task has no access.
/// </summary>
public sealed class AccessTools(Db db, ConnectionKinds kinds, ConnectionReach reach, TaskAccess access)
{
    public const string FindTool = "cowork_find_resources", RequestTool = "cowork_request_access";

    public static IEnumerable<JsonObject> Definitions() =>
    [
        new()
        {
            ["name"] = FindTool,
            ["description"] = "What the company's connections reach that this task may use: repositories on its git hosts, and teams in its outside tools " +
                "(an issue tracker), and whether this task may use each already (the project's own, or allowed), is waiting for an answer, or would have to ask. Use it to " +
                "find a repository or team you were told about by name.",
            ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Part of a repository's name, like checkout. Default: everything." } }, ["required"] = new JsonArray() },
        },
        new()
        {
            ["name"] = RequestTool,
            ["description"] = "Ask for access to a repository for this task: read to clone and fetch, write to push your branch; or to a team in an outside tool, " +
                "as <tool>:<team> (linear:PAY), or <tool>:account-wide for what names no team: read, or write to comment and change issues. The project's own repositories are granted at once; anything else " +
                "asks whoever answers for you, and you get a message when they answer. A tool call that needs access asks by itself too. Access lasts until this thread is resolved.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["resource"] = new JsonObject { ["type"] = "string", ["description"] = "The repository: owner/name, like lumen-labs/checkout-app, or its address; or a tool's team as <tool>:<team>, like linear:PAY, or <tool>:account-wide for what names no team." },
                    ["level"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("read", "write"), ["description"] = "read (clone, fetch) or write (push your branch)." },
                    ["why"] = new JsonObject { ["type"] = "string", ["description"] = "Why this task needs it, in a sentence: whoever answers reads it." },
                },
                ["required"] = new JsonArray("resource", "level", "why"),
            },
        },
    ];

    public async Task<(string Text, bool Error, object Detail)> Find(Mcp.Caller who, JsonObject args, CancellationToken ct = default)
    {
        var query = ((string?)args["query"])?.Trim() ?? "";
        List<ConnectionRow> live; List<AccessRow> mine; List<(string Host, string Resource)> standing; MemberRow? agent; string? owner;
        using (var c = db.Open())
        {
            agent = Q.Member(c, who.AgentId);
            owner = c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@o", new { o = agent?.OwnerId });
            live = ConnectionKinds.Live(c);
            mine = c.Query<AccessRow>("SELECT * FROM task_access WHERE thread_id=@t AND agent_id=@a AND task_over=0 AND connection_gone=0 ORDER BY requested_at", new { t = who.ThreadId, a = who.AgentId }).ToList();
            standing = c.Query<(string, string)>(@"SELECT s.host, s.resource FROM standing_access s JOIN channels ch ON ch.project_id=s.project_id JOIN threads th ON th.channel_id=ch.id
                WHERE th.root_id=@t", new { t = who.ThreadId }).ToList();
        }
        if (agent is { IsTeamAgent: false })
            return ($"{agent.Handle} runs on {owner ?? "its owner"}'s machine and uses the git login there. CoWork's connections are for team agents, in sandboxes.", true, new { personal = true });
        var sb = new StringBuilder();
        var count = 0; string? example = null;
        foreach (var con in live)
        {
            if (kinds.Find(con.Kind) is not { GitHost: not null } kind) continue;
            IReadOnlyList<Resource>? list; string? error;
            using (var c = db.Open()) (list, error) = await reach.Get(c, kind, con, ct);
            if (list is null) { sb.Line($"{con.Account} on {kind.Name}: couldn't ask what it reaches ({error})"); continue; }
            foreach (var r in list.Where(r => query.Length == 0 || r.Id.Contains(query, StringComparison.OrdinalIgnoreCase)))
            {
                count++; example ??= $"https://{kind.GitHost}/{r.Id}";
                var has = mine.Where(m => m.ConnectionId == con.Id && string.Equals(m.Resource, r.Id, StringComparison.OrdinalIgnoreCase)).ToList();
                var state = has.FirstOrDefault(m => m.State == "granted") is { } g ? $"granted: {g.Level}, until this task ends"
                    : has.FirstOrDefault(m => m.State == "asking") is { } w ? $"{w.Level}: asked, waiting for an answer"
                    : standing.Any(s => s.Host == kind.GitHost && string.Equals(s.Resource, r.Id, StringComparison.OrdinalIgnoreCase)) ? "the project's own: use it without asking (write)"
                    : "ask for it with cowork_request_access";
                sb.Line($"- {r.Id} ({kind.Name}{(r.Private ? ", private" : "")}{(r.DefaultBranch is { } b ? $", default branch {b}" : "")}): {state}");
            }
        }
        // the teams of the company's outside tools: the project's own (its tools), what this task was allowed, and what it would ask for
        List<ProjectTools.Row> tools;
        using (var c = db.Open())
            tools = c.Query<ProjectTools.Row>("SELECT s.* FROM standing_tools s JOIN channels ch ON ch.project_id=s.project_id JOIN threads th ON th.channel_id=ch.id WHERE th.root_id=@t", new { t = who.ThreadId }).ToList();
        foreach (var con in live)
        {
            if (kinds.Find(con.Kind) is not IToolKind kind) continue;
            IReadOnlyList<Resource>? list; string? error;
            using (var c = db.Open()) (list, error) = await reach.Get(c, kind, con, ct);
            if (list is null) { sb.Line($"{con.Account} on {kind.Name}: couldn't ask what it reaches ({error})"); continue; }
            foreach (var r in kind.WithAccountWide(list).Where(r => query.Length == 0 || r.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || string.Equals(r.Key, query, StringComparison.OrdinalIgnoreCase)))
            {
                count++;
                var has = mine.Where(m => m.ConnectionId == con.Id && m.Resource == r.Id).ToList();
                var own = tools.FirstOrDefault(t => t.ConnectionId == con.Id && t.Resource == r.Id);
                var state = has.FirstOrDefault(m => m.State == "granted") is { } g ? $"granted: {g.Level}, until this task ends"
                    : has.FirstOrDefault(m => m.State == "asking") is { } w ? $"{w.Level}: asked, waiting for an answer"
                    : own is not null ? (own.Writes == 1 ? "the project's own: read and write without asking" : "the project's own: read without asking; a write asks")
                    : $"ask for it by using it, or with cowork_request_access (resource {kind.Id}:{(r.IsAccountWide ? r.Id : r.Key ?? r.Name)})";
                sb.Line($"- {kind.Name} · {kind.Named(r.Id, r.Name)}{(r.Key is { } k ? $" ({k})" : r.IsAccountWide ? $" ({kind.AccountWide})" : "")}: {state}");
            }
        }
        if (count == 0 && sb.Length == 0)
            return (live.Count == 0 ? "The company has no connections yet: an admin adds them in Connections." : $"Nothing the company's connections reach matches \"{query}\".", false, new { query, found = 0 });
        var head = $"What the company's connections reach, for this task{(query.Length > 0 ? $", matching \"{query}\"" : "")}:\n";
        var foot = example is null ? "" : $"\nUse plain git, like `git clone {example}`: CoWork adds a credential on the way out. A clone or push you have no access for asks by itself.";
        return (head + sb.ToString().TrimEnd() + foot, false, new { query, found = count });
    }

    public async Task<(string Text, bool Error, object Detail)> Request(Mcp.Caller who, JsonObject args, CancellationToken ct = default)
    {
        var resource = ((string?)args["resource"])?.Trim() ?? "";
        if (resource.Length == 0) return ("Say which repository: owner/name, like lumen-labs/checkout-app.", true, new { });
        var o = await access.Request(new RequestAccess(who.ThreadId, who.AgentId, resource, (string?)args["level"] ?? "", (string?)args["why"] ?? "", "tool"), ct);
        var text = o.State == "asking" ? o.Text + " You'll get a message when they answer: end your turn now rather than waiting." : o.Text;
        return (text, o.State == "refused", new { resource = o.Resource ?? resource, state = o.State, level = (string?)args["level"] });
    }
}
