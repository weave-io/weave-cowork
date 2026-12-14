using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>Where the Linear kind finds Linear: its web address (the OAuth authorize page), its API (the token endpoint and GraphQL) and its
/// hosted MCP server. Configuration (COWORK_LINEAR__WEBURL, __APIURL, __MCPURL) points them at the stand-in the live checks use.</summary>
public sealed record LinearOptions(string WebUrl, string ApiUrl, string McpUrl)
{
    public static LinearOptions From(IConfiguration cfg) => new(
        (cfg["COWORK_LINEAR:WEBURL"] ?? "https://linear.app").TrimEnd('/'),
        (cfg["COWORK_LINEAR:APIURL"] ?? "https://api.linear.app").TrimEnd('/'),
        cfg["COWORK_LINEAR:MCPURL"] ?? "https://mcp.linear.app/mcp");

    /// <summary>The MCP kind, configured for Linear: CoWork's OAuth application installed in the company's workspace, acting as itself
    /// (<c>actor=app</c>), with read and write scopes; what it may do in a task is the tool gateway's to decide.</summary>
    public McpKindOptions Kind => new("linear", "Linear", "Install CoWork's app in your workspace; it acts as CoWork",
        WebUrl + "/oauth/authorize", ApiUrl + "/oauth/token", McpUrl, "read,write",
        new Dictionary<string, string> { ["actor"] = "app", ["prompt"] = "consent" });
}

/// <summary>
/// Linear's specifics for the MCP kind (everything Linear-specific is in this file). A resource is a <b>team</b>: its id, its name (Checkout)
/// and its key (LUM), which every issue identifier in it starts with (LUM-142). Decided 14 December 2026: tool scope is per team, and this kind
/// says how a call names one.
/// <list type="bullet">
/// <item>A call names a team by a team argument (<c>team</c>, <c>teamId</c>, <c>teamKey</c>, <c>teams</c>: its key, name or id; get_team's
/// <c>query</c>), or by an issue identifier in an issue argument (<c>issueId</c>, <c>parentId</c>, <c>issue</c>, <c>parent</c>, and <c>id</c> in
/// an issue tool). An issue named by its internal id is unclear: CoWork can't tell its team without asking Linear.</item>
/// <item>A call writes unless Linear's tool says <c>readOnlyHint</c>, or, when it says nothing, its name is one of Linear's reading tools
/// (get_, list_, search_ …). An unknown tool writes.</item>
/// <item>Who asked goes in what people read: a comment's body, and a new issue's description (or a changed one).</item>
/// <item>A result names a team by an issue's identifier, or its <c>team</c>, <c>teamId</c> or <c>teamKey</c>.</item>
/// </list>
/// </summary>
public sealed class LinearTool(LinearOptions options) : IToolSpecifics
{
    static readonly Regex Identifier = new(@"^([A-Za-z][A-Za-z0-9_]{0,9})-(\d{1,9})$", RegexOptions.Compiled);
    static readonly Regex IdentifierInText = new(@"\b([A-Z][A-Z0-9_]{0,9})-\d{1,9}\b", RegexOptions.Compiled);
    static readonly string[] TeamArguments = ["team", "teamId", "teamKey", "teams", "teamIds"];
    static readonly string[] IssueArguments = ["issueId", "parentId", "issue", "parent"];
    static readonly string[] ReadPrefixes = ["get_", "list_", "search_", "extract_", "fetch_"];
    static readonly HashSet<string> CommentTools = ["create_comment", "save_comment", "update_comment"];
    static readonly HashSet<string> IssueTools = ["save_issue", "create_issue", "update_issue"];

    public (string One, string Many) ResourceNoun => ("team", "teams");
    public string SetupNote => "Make an OAuth application in Linear first, in the workspace agents will work in (Settings → API → OAuth applications), " +
        "with {callback} as its callback URL. Then enter its client ID and secret here. Connecting installs it in the workspace, where it acts as itself, " +
        "as CoWork. The secret is kept encrypted on this server.";
    public string Summary(ConnectionRow connection) => $"CoWork's app in the {connection.Account} workspace · acts as CoWork";

    public async Task<(string Account, string ExternalId)> AccountAsync(HttpClient http, string token, CancellationToken ct)
    {
        var data = await GraphQl(http, token, "{ organization { id name urlKey } }", ct);
        var org = data["organization"] ?? throw new ConnectionException("Linear didn't say which workspace CoWork's app is in.");
        return ((string?)org["name"] ?? (string?)org["urlKey"] ?? "Linear", (string?)org["id"] ?? throw new ConnectionException("Linear didn't say which workspace CoWork's app is in."));
    }

    public async Task<IReadOnlyList<Resource>> ReachAsync(HttpClient http, string token, CancellationToken ct)
    {
        var data = await GraphQl(http, token, "{ teams(first: 250) { nodes { id key name private } } }", ct);
        return (data["teams"]?["nodes"] as JsonArray ?? new JsonArray())
            .Select(t => new Resource((string?)t?["id"] ?? "", (string?)t?["name"] ?? "", null, (bool?)t?["private"] ?? false, (string?)t?["key"]))
            .Where(r => r.Id.Length > 0).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    async Task<JsonNode> GraphQl(HttpClient http, string token, string query, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, options.ApiUrl + "/graphql")
        { Content = new StringContent(new JsonObject { ["query"] = query }.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, ct); }
        catch (HttpRequestException e) { throw new ConnectionException($"Linear couldn't be reached ({e.Message})."); }
        using (res)
        {
            if (res.StatusCode == HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException("Linear refused the token.");
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonNode? body = null;
            try { body = JsonNode.Parse(text); } catch (JsonException) { }
            if (!res.IsSuccessStatusCode || body?["data"] is not { } data)
                throw new ConnectionException($"Linear said {(int)res.StatusCode}{((string?)body?["errors"]?[0]?["message"] is { } m ? $": {m}" : "")}.");
            return data;
        }
    }

    // ---- calls -------------------------------------------------------------------------------------------------------------------------------

    static bool IsIssueTool(string tool) => tool.Contains("issue") && !tool.Contains("issue_status") && !tool.Contains("issue_label");
    static string? Str(JsonObject args, string key) => args[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    /// <summary>The issue the call is about, as it named it (LUM-142, or an internal id), or null.</summary>
    static string? IssueOf(ToolCall call)
    {
        foreach (var k in IssueArguments) if (Str(call.Arguments, k) is { } v) return v;
        return IsIssueTool(call.Tool) ? Str(call.Arguments, "id") ?? Str(call.Arguments, "identifier") : null;
    }

    public ToolCallScope Scope(ToolCall call)
    {
        var named = new List<string>(); var unclear = false;
        foreach (var k in TeamArguments)
        {
            if (Str(call.Arguments, k) is { } team) named.Add(team);
            else if (call.Arguments[k] is JsonArray list) named.AddRange(list.Select(t => (string?)t).OfType<string>().Where(t => t.Trim().Length > 0).Select(t => t.Trim()));
        }
        if (call.Tool == "get_team" && (Str(call.Arguments, "query") ?? Str(call.Arguments, "id")) is { } q) named.Add(q);
        var issues = IssueArguments.Select(k => Str(call.Arguments, k)).Append(IsIssueTool(call.Tool) ? Str(call.Arguments, "id") ?? Str(call.Arguments, "identifier") : null).OfType<string>();
        foreach (var issue in issues)
        {
            if (Identifier.Match(issue) is { Success: true } m) named.Add(m.Groups[1].Value.ToUpperInvariant());
            else unclear = true;
        }
        var writes = call.ReadOnlyHint is { } readOnly ? !readOnly : !ReadPrefixes.Any(p => call.Tool.StartsWith(p, StringComparison.Ordinal));
        return new ToolCallScope(named.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), writes, unclear);
    }

    public Resource? Resolve(string named, IReadOnlyList<Resource> reach) =>
        reach.FirstOrDefault(r => r.Id == named)
        ?? reach.FirstOrDefault(r => string.Equals(r.Key, named, StringComparison.OrdinalIgnoreCase))
        ?? reach.FirstOrDefault(r => string.Equals(r.Name, named, StringComparison.OrdinalIgnoreCase));

    public JsonObject Attribute(ToolCall call, string line)
    {
        var args = (JsonObject)call.Arguments.DeepClone();
        static string With(string? text, string line) =>
            string.IsNullOrWhiteSpace(text) ? line : text.TrimEnd().EndsWith(line, StringComparison.Ordinal) ? text : text.TrimEnd() + "\n\n" + line;
        if (CommentTools.Contains(call.Tool)) args["body"] = With(Str(args, "body"), line);
        else if (IssueTools.Contains(call.Tool))
        {
            var creating = Str(args, "id") is null;
            if (creating || Str(args, "description") is not null) args["description"] = With(Str(args, "description"), line);
        }
        return args;
    }

    public string Describe(ToolCall call) => Words(call, past: false);
    public string? Text(ToolCall call) =>
        CommentTools.Contains(call.Tool) ? Str(call.Arguments, "body") : IssueTools.Contains(call.Tool) ? Str(call.Arguments, "description") ?? Str(call.Arguments, "title") : null;
    public string Done(ToolCall call) => Words(call, past: true);

    static string Words(ToolCall call, bool past)
    {
        var issue = IssueOf(call) is { } i && Identifier.IsMatch(i) ? i.ToUpperInvariant() : "an issue";
        var team = TeamArguments.Select(k => Str(call.Arguments, k)).FirstOrDefault(t => t is not null);
        string V(string now, string then) => past ? then : now;
        return call.Tool switch
        {
            "create_comment" or "save_comment" => $"{V("comment", "Commented")} on {issue}",
            "list_comments" => $"{V("read", "Read")} the comments on {issue}",
            "get_issue" => $"{V("read", "Read")} {issue}",
            "list_issues" or "list_my_issues" => $"{V("list", "Listed")} issues{(team is null ? "" : $" in {team}")}",
            "save_issue" or "update_issue" when Str(call.Arguments, "id") is not null => $"{V("change", "Changed")} {issue}",
            "save_issue" or "create_issue" => $"{V("create", "Created")} an issue{(team is null ? "" : $" in {team}")}",
            _ => $"{V("use", "Used")} {call.Tool}",
        };
    }

    // ---- results -----------------------------------------------------------------------------------------------------------------------------

    public FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead)
    {
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (JsonException) { }
        // not JSON: CoWork can't take parts out, so a result that names an issue in a team the task can't read is refused whole
        if (json is null)
        {
            var refused = IdentifierInText.Matches(text).Select(m => Resolve(m.Groups[1].Value, reach)).OfType<Resource>().Where(r => !mayRead(r.Id))
                .Select(r => r.Id).Distinct().ToList();
            return new FilteredResult(text, 0, refused);
        }
        if (json is JsonObject root && TeamOf(root, reach) is { } own && !mayRead(own.Id)) return new FilteredResult(text, 0, [own.Id]);
        var leftOut = 0;
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonArray list:
                    for (var i = list.Count - 1; i >= 0; i--)
                        if (list[i] is JsonObject item && TeamOf(item, reach) is { } team && !mayRead(team.Id)) { list.RemoveAt(i); leftOut++; }
                        else Walk(list[i]);
                    break;
                case JsonObject o:
                    foreach (var (_, v) in o.ToList()) Walk(v);
                    break;
            }
        }
        Walk(json);
        return new FilteredResult(leftOut == 0 ? text : json.ToJsonString(), leftOut, []);
    }

    /// <summary>The team a result's object belongs to: an issue's by its identifier, else its team field. A team it names that the connection
    /// doesn't reach counts as one the task can't read. Null for an object that names none (a team itself, a person, a comment).</summary>
    Resource? TeamOf(JsonObject o, IReadOnlyList<Resource> reach)
    {
        string? named = null;
        if (Str(o, "identifier") is { } id && Identifier.Match(id) is { Success: true } m) named = m.Groups[1].Value.ToUpperInvariant();
        else if (o["team"] is JsonObject t) named = Str(t, "id") ?? Str(t, "key") ?? Str(t, "name");
        else named = Str(o, "teamId") ?? Str(o, "teamKey") ?? (o.ContainsKey("identifier") || o.ContainsKey("title") ? Str(o, "team") : null);
        if (named is null) return null;
        return Resolve(named, reach) ?? new Resource(named, named, null, true, named);
    }
}
