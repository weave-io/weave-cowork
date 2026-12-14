using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CoWork.Server.Tests;

/// <summary>
/// A pretend Linear on a real port, for the MCP kind configured for Linear: CoWork's OAuth application (client lin-client-1), installed in the
/// Lumen Labs workspace, whose teams are Checkout (LUM), Payments (PAY) and Growth (GRO). Like Linear, it hands out a refresh token with the
/// first access token and replaces the refresh token each time it is used, and its GraphQL API and hosted MCP server take only a live access
/// token as <c>Authorization: Bearer</c>. Its MCP server (Streamable HTTP, JSON answers, a session id) has a few of Linear's tools, and it
/// remembers every call that reached it, with the bearer it came with.
/// </summary>
public sealed class FakeLinear : IAsyncDisposable
{
    public const string ClientIdValue = "lin-client-1", ClientSecretValue = "lin-secret-very-secret", Code = "lin-code-1";
    public const string Workspace = "Lumen Labs", WorkspaceId = "org-lumen-labs";
    public static readonly (string Id, string Key, string Name)[] Teams = [("team-checkout", "LUM", "Checkout"), ("team-payments", "PAY", "Payments"), ("team-growth", "GRO", "Growth")];

    readonly WebApplication _app;
    public string Url { get; private set; } = "";
    /// <summary>The refresh token Linear accepts now (the one before stops working once used).</summary>
    public string? Refresh { get; private set; }
    /// <summary>Every access token handed out.</summary>
    public readonly ConcurrentQueue<string> AccessTokens = new();
    /// <summary>Every refresh that was refused (an old refresh token).</summary>
    public int RefusedRefreshes;
    /// <summary>Every MCP tools/call that reached it: the tool, its arguments, and the Authorization it came with.</summary>
    public readonly ConcurrentQueue<(string Tool, JsonObject Arguments, string Authorization)> Calls = new();
    /// <summary>Comments made, per issue.</summary>
    public readonly ConcurrentDictionary<string, List<string>> Comments = new();

    FakeLinear(WebApplication app) { _app = app; }

    static string NewToken(string prefix) => prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    bool Live(HttpContext ctx) => AccessTokens.Contains(ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", ""));

    public static async Task<FakeLinear> Start()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var me = new FakeLinear(app);
        app.MapPost("/oauth/token", async (HttpContext ctx) =>
        {
            var form = await ctx.Request.ReadFormAsync();
            if (form["client_id"] != ClientIdValue || form["client_secret"] != ClientSecretValue) return Results.Json(new { error = "invalid_client" }, statusCode: 401);
            var grant = form["grant_type"].ToString();
            if (grant == "authorization_code" && form["code"] != Code) return Results.Json(new { error = "invalid_grant", error_description = "The code is not valid." }, statusCode: 400);
            if (grant == "refresh_token" && (me.Refresh is null || form["refresh_token"] != me.Refresh))
            { Interlocked.Increment(ref me.RefusedRefreshes); return Results.Json(new { error = "invalid_grant", error_description = "The refresh token is not valid." }, statusCode: 400); }
            if (grant is not ("authorization_code" or "refresh_token")) return Results.Json(new { error = "unsupported_grant_type" }, statusCode: 400);
            var access = NewToken("lin_oauth_"); me.AccessTokens.Enqueue(access);
            me.Refresh = NewToken("lin_refresh_");
            return Results.Json(new { access_token = access, token_type = "Bearer", expires_in = 86399, scope = "read,write", refresh_token = me.Refresh });
        });
        app.MapPost("/graphql", async (HttpContext ctx) =>
        {
            if (!me.Live(ctx)) return Results.Json(new { errors = new[] { new { message = "Authentication required" } } }, statusCode: 401);
            var query = (string?)(await JsonNode.ParseAsync(ctx.Request.Body))?["query"] ?? "";
            if (query.Contains("organization")) return Results.Json(new { data = new { organization = new { id = WorkspaceId, name = Workspace, urlKey = "lumen-labs" } } });
            if (query.Contains("teams")) return Results.Json(new { data = new { teams = new { nodes = Teams.Select(t => new { id = t.Id, key = t.Key, name = t.Name, @private = false }) } } });
            return Results.Json(new { errors = new[] { new { message = "Unknown query" } } }, statusCode: 400);
        });
        app.MapPost("/mcp", async (HttpContext ctx) =>
        {
            if (!me.Live(ctx)) { ctx.Response.Headers.WWWAuthenticate = "Bearer error=\"invalid_token\""; return Results.Json(new { error = "invalid_token" }, statusCode: 401); }
            var msg = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            var id = msg["id"]?.DeepClone();
            if (id is null) return Results.StatusCode(202);
            JsonNode result;
            switch ((string?)msg["method"])
            {
                case "initialize":
                    ctx.Response.Headers["Mcp-Session-Id"] = "linear-session-1";
                    result = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = "linear", ["version"] = "1" } };
                    break;
                case "tools/list": result = new JsonObject { ["tools"] = Tools() }; break;
                case "tools/call":
                {
                    var name = (string?)msg["params"]?["name"] ?? "";
                    var args = msg["params"]?["arguments"] as JsonObject ?? new JsonObject();
                    me.Calls.Enqueue((name, (JsonObject)args.DeepClone(), ctx.Request.Headers.Authorization.ToString()));
                    result = me.Call(name, args);
                    break;
                }
                default: return Results.Json(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" } });
            }
            return Results.Text(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(), "application/json");
        });
        await app.StartAsync();
        me.Url = app.Urls.First();
        return me;
    }

    static JsonObject Tool(string name, string description, bool? readOnly, params string[] args) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(args.Select(a => KeyValuePair.Create(a, (JsonNode?)new JsonObject { ["type"] = "string" }))) },
        ["annotations"] = readOnly is null ? new JsonObject() : new JsonObject { ["readOnlyHint"] = readOnly },
    };

    static JsonArray Tools() =>
    [
        Tool("get_issue", "Retrieve an issue by its id or identifier", true, "id"),
        Tool("list_issues", "List issues in the workspace", true, "team", "query"),
        Tool("list_comments", "List the comments of an issue", true, "issueId"),
        Tool("list_teams", "List the teams in the workspace", true),
        Tool("create_comment", "Create a comment on an issue", false, "issueId", "body"),
        Tool("save_issue", "Create or update an issue", null, "id", "title", "team", "description"),
    ];

    static readonly Dictionary<string, (string Team, string Title)> Issues = new()
    {
        ["LUM-142"] = ("team-checkout", "Refunds round the whole order instead of each line"),
        ["PAY-7"] = ("team-payments", "Payouts in yen are off by one"),
    };

    static JsonObject IssueJson(string identifier)
    {
        var (team, title) = Issues[identifier];
        var t = Teams.First(x => x.Id == team);
        return new JsonObject { ["id"] = "issue-" + identifier.ToLowerInvariant(), ["identifier"] = identifier, ["title"] = title, ["team"] = new JsonObject { ["id"] = t.Id, ["key"] = t.Key, ["name"] = t.Name } };
    }

    static JsonObject Text(JsonNode json, bool error = false) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = json.ToJsonString() }), ["isError"] = error };

    JsonObject Call(string name, JsonObject args)
    {
        string? A(string k) => (string?)args[k];
        switch (name)
        {
            case "get_issue":
                return A("id") is { } id && Issues.ContainsKey(id) ? Text(IssueJson(id)) : Text(new JsonObject { ["error"] = "Issue not found" }, true);
            case "list_issues":
            {
                var team = Teams.FirstOrDefault(t => t.Name == A("team") || t.Key == A("team") || t.Id == A("team"));
                return Text(new JsonArray(Issues.Keys.Where(k => team.Id is null || Issues[k].Team == team.Id).Select(k => (JsonNode)IssueJson(k)).ToArray()));
            }
            case "list_comments": return Text(new JsonArray(Comments.GetValueOrDefault(A("issueId") ?? "")?.Select(c => (JsonNode)new JsonObject { ["body"] = c }).ToArray() ?? []));
            case "list_teams": return Text(new JsonArray(Teams.Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["key"] = t.Key, ["name"] = t.Name }).ToArray()));
            case "create_comment":
                Comments.AddOrUpdate(A("issueId") ?? "", _ => [A("body") ?? ""], (_, l) => { l.Add(A("body") ?? ""); return l; });
                return Text(new JsonObject { ["id"] = "comment-" + Comments.Values.Sum(l => l.Count), ["body"] = A("body") });
            case "save_issue": return Text(new JsonObject { ["id"] = "issue-new", ["identifier"] = "LUM-143", ["title"] = A("title") });
            default: return Text(new JsonObject { ["error"] = "Unknown tool" }, true);
        }
    }

    /// <summary>The settings that point a server's Linear kind here.</summary>
    public IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    {
        ["COWORK_LINEAR__WEBURL"] = Url, ["COWORK_LINEAR__APIURL"] = Url, ["COWORK_LINEAR__MCPURL"] = Url + "/mcp",
    };

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}
