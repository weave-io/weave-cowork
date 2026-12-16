using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CoWork.Server.Tests;

/// <summary>
/// A pretend Google on a real port, for a package over several MCP servers with a lookup: its token endpoint (an authorization code for an
/// access token, a refresh token and an OpenID Connect ID token naming CoWork's account, cowork@lumenlabs.example; refreshing gives a new access
/// token and keeps the refresh token, as Google does), and two MCP servers, Drive's (/drive/mcp) and Docs' (/docs/mcp), in the shapes Google's
/// publish (checked 16 December 2026: get_file_metadata answers sharedDriveId, "only populated for items in shared drives"). Lumen Labs has two
/// shared drives, Checkout and Finance; Refund rules is in Checkout, Payroll in Finance, and My notes in no shared drive.
/// </summary>
public sealed class FakeGoogle : IAsyncDisposable
{
    public const string ClientIdValue = "g-client-1.apps.example", ClientSecretValue = "g-secret-very-secret", Code = "g-code-1";
    public const string Email = "cowork@lumenlabs.example", Subject = "104-cowork";
    public static readonly (string Id, string Title, string? Drive)[] Files =
        [("doc-refund-rules", "Refund rules", "drive-checkout"), ("doc-payroll", "Payroll", "drive-finance"), ("doc-my-notes", "My notes", null)];
    public static readonly (string Id, string Name)[] Drives = [("drive-checkout", "Checkout"), ("drive-finance", "Finance")];

    readonly WebApplication _app;
    public string Url { get; private set; } = "";
    public readonly ConcurrentQueue<string> AccessTokens = new();
    /// <summary>Every tools/call that reached it: which server, the tool, its arguments and the Authorization it came with.</summary>
    public readonly ConcurrentQueue<(string Server, string Tool, JsonObject Arguments, string Authorization)> Calls = new();
    /// <summary>When true, both servers also have a tool named <c>search</c>: a name two servers share.</summary>
    public bool ShareAToolName;
    string? _refresh;

    FakeGoogle(WebApplication app) { _app = app; }

    static string NewToken(string prefix) => prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    bool Live(HttpContext ctx) => AccessTokens.Contains(ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", ""));

    public static async Task<FakeGoogle> Start()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var me = new FakeGoogle(app);
        app.MapPost("/token", async (HttpContext ctx) =>
        {
            var form = await ctx.Request.ReadFormAsync();
            if (form["client_id"] != ClientIdValue || form["client_secret"] != ClientSecretValue) return Results.Json(new { error = "invalid_client" }, statusCode: 401);
            var grant = form["grant_type"].ToString();
            if (grant == "authorization_code" && form["code"] != Code) return Results.Json(new { error = "invalid_grant", error_description = "Bad code." }, statusCode: 400);
            if (grant == "refresh_token" && form["refresh_token"] != me._refresh) return Results.Json(new { error = "invalid_grant", error_description = "Bad refresh token." }, statusCode: 400);
            var access = NewToken("ya29.fake-"); me.AccessTokens.Enqueue(access);
            if (grant == "refresh_token") return Results.Json(new { access_token = access, expires_in = 3599, token_type = "Bearer" });
            me._refresh = NewToken("1//fake-");
            var idToken = $"{B64("""{"alg":"RS256","typ":"JWT"}""")}.{B64(new JsonObject { ["iss"] = "https://accounts.example", ["sub"] = Subject, ["email"] = Email, ["aud"] = ClientIdValue }.ToJsonString())}.signature";
            return Results.Json(new { access_token = access, expires_in = 3599, token_type = "Bearer", refresh_token = me._refresh, id_token = idToken });
        });
        app.MapPost("/drive/mcp", (Delegate)((HttpContext ctx) => me.Mcp(ctx, "drive")));
        app.MapPost("/docs/mcp", (Delegate)((HttpContext ctx) => me.Mcp(ctx, "docs")));
        await app.StartAsync();
        me.Url = app.Urls.First();
        return me;
    }

    async Task<IResult> Mcp(HttpContext ctx, string server)
    {
        if (!Live(ctx)) return Results.Json(new { error = "invalid_token" }, statusCode: 401);
        var msg = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
        var id = msg["id"]?.DeepClone();
        if (id is null) return Results.StatusCode(202);
        JsonNode result;
        switch ((string?)msg["method"])
        {
            case "initialize": result = new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = server } }; break;
            case "tools/list": result = new JsonObject { ["tools"] = server == "drive" ? DriveTools() : DocsTools() }; break;
            case "tools/call":
            {
                var name = (string?)msg["params"]?["name"] ?? "";
                var args = msg["params"]?["arguments"] as JsonObject ?? new JsonObject();
                Calls.Enqueue((server, name, (JsonObject)args.DeepClone(), ctx.Request.Headers.Authorization.ToString()));
                result = server == "drive" ? Drive(name, args) : Docs(name, args);
                break;
            }
            default: return Results.Json(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" } });
        }
        return Results.Text(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result }.ToJsonString(), "application/json");
    }

    static JsonObject Tool(string name, bool readOnly, params string[] args) => new()
    {
        ["name"] = name, ["description"] = name,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject(args.Select(a => KeyValuePair.Create(a, (JsonNode?)new JsonObject { ["type"] = "string" }))) },
        ["annotations"] = new JsonObject { ["readOnlyHint"] = readOnly },
    };

    JsonArray DriveTools()
    {
        var tools = new JsonArray(Tool("list_shared_drives", true, "pageSize", "pageToken"), Tool("get_file_metadata", true, "fileId"), Tool("search_files", true, "query"),
            Tool("read_file_content", true, "fileId"), Tool("add_comment_reply", false, "fileId", "commentId", "replyContent"));
        if (ShareAToolName) tools.Add(Tool("search", true, "query"));
        return tools;
    }

    JsonArray DocsTools()
    {
        var tools = new JsonArray(Tool("read_doc", true, "documentId"), Tool("update_doc", false, "documentId", "requests"));
        if (ShareAToolName) tools.Add(Tool("search", true, "query"));
        return tools;
    }

    static JsonObject Text(JsonNode json, bool error = false) => new() { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = json.ToJsonString() }), ["isError"] = error };

    static JsonObject FileJson((string Id, string Title, string? Drive) f)
    {
        var o = new JsonObject { ["id"] = f.Id, ["title"] = f.Title, ["mimeType"] = "application/vnd.google-apps.document" };
        if (f.Drive is not null) o["sharedDriveId"] = f.Drive;           // "only populated for items in shared drives"
        return o;
    }

    static JsonObject Drive(string name, JsonObject args)
    {
        string? A(string k) => (string?)args[k];
        var file = Files.FirstOrDefault(f => f.Id == A("fileId"));
        return name switch
        {
            "list_shared_drives" => Text(new JsonObject { ["sharedDrives"] = new JsonArray(Drives.Select(d => (JsonNode)new JsonObject { ["id"] = d.Id, ["name"] = d.Name }).ToArray()) }),
            "get_file_metadata" or "read_file_content" when file.Id is null => Text(new JsonObject { ["error"] = $"File not found: {A("fileId")}." }, true),
            "get_file_metadata" => Text(FileJson(file)),
            "read_file_content" => Text(new JsonObject { ["title"] = file.Title, ["fileContent"] = $"The text of {file.Title}." }),
            "search_files" => Text(new JsonObject { ["files"] = new JsonArray(Files.Select(f => (JsonNode)FileJson(f)).ToArray()) }),
            "search" => Text(new JsonObject { ["from"] = "drive" }),
            _ => Text(new JsonObject { ["ok"] = true }),
        };
    }

    static JsonObject Docs(string name, JsonObject args) => name switch
    {
        "read_doc" => Text(new JsonObject { ["content"] = new JsonObject { ["text"] = $"The text of {Files.FirstOrDefault(f => f.Id == (string?)args["documentId"]).Title}." } }),
        "search" => Text(new JsonObject { ["from"] = "docs" }),
        _ => Text(new JsonObject { ["replies"] = new JsonArray() }),
    };

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}

/// <summary>A Google Docs connection package over <see cref="FakeGoogle"/>'s two MCP servers, as examples/connection-packages/google-docs
/// declares it, with its addresses at the fake: a resource is a shared drive, and a call that names only a file is placed by a lookup.</summary>
public static class GooglePackage
{
    public static JsonObject Manifest(string url, bool lookup = true)
    {
        var m = JsonNode.Parse(File.ReadAllText(Path.Combine(Repo.Root, "examples", "connection-packages", "google-docs", "connection.json")))!.AsObject();
        m["connect"]!["oauth"]!["authorize"] = url + "/authorize";
        m["connect"]!["oauth"]!["token"] = url + "/token";
        m["mcp"] = new JsonArray(new JsonObject { ["name"] = "docs", ["url"] = url + "/docs/mcp" }, new JsonObject { ["name"] = "drive", ["url"] = url + "/drive/mcp" });
        if (!lookup) foreach (var r in m["resources"]!["sharedDrive"]!["named"]!.AsArray().OfType<JsonObject>()) r.Remove("lookup");
        return m;
    }

    /// <summary>Alex installs it, sets its kind up with the fake's OAuth client and connects CoWork's account: the connection's id.</summary>
    public static async Task<long> Connected(TestApp app, Person admin, string url)
    {
        (await ConnectionPackageZip.Install(admin, ConnectionPackageZip.Zip(Manifest(url)))).EnsureSuccessStatusCode();
        (await admin.Http.PutAsJsonAsync("/api/connections/kinds/google-docs", new { settings = new Dictionary<string, string> { ["clientId"] = FakeGoogle.ClientIdValue }, secret = FakeGoogle.ClientSecretValue })).EnsureSuccessStatusCode();
        var authorize = await admin.Http.GetAsync("/api/connections/google-docs/authorize");
        var state = System.Web.HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["state"];
        await admin.Http.GetAsync($"/api/connections/callback?code={FakeGoogle.Code}&state={Uri.EscapeDataString(state!)}");
        return Dapper.SqlMapper.ExecuteScalar<long>(app.Sql(), "SELECT id FROM connections WHERE kind='google-docs' AND removed_at IS NULL");
    }
}

/// <summary>The repository this checkout is: the folder with CoWork.slnx above the tests.</summary>
public static class Repo
{
    public static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CoWork.slnx"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("No CoWork.slnx above the tests.");
        }
    }
}
