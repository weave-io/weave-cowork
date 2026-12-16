using System.Collections.Concurrent;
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
/// A pretend GitHub on a real port, for the GitHub connection kind: CoWork's app (id 4242, named cowork-lumen, its private key made here),
/// installed as installation 77 on the lumen-labs organisation, which has checkout-app, payments-api and design-notes. It checks the app's
/// signed token the way GitHub does (RS256 with the app's key, issued by its id) and remembers every installation token it hands out, with
/// what it was narrowed to.
/// </summary>
public sealed class FakeGitHub : IAsyncDisposable
{
    public const string AppId = "4242", AppName = "cowork-lumen", Organisation = "lumen-labs";
    public const long Installation = 77;
    public static readonly string[] Repositories = ["checkout-app", "payments-api", "design-notes"];

    readonly WebApplication _app;
    readonly RSA _key = RSA.Create(2048);
    public string Url { get; private set; } = "";
    public string PrivateKeyPem => _key.ExportRSAPrivateKeyPem();
    /// <summary>Calls that came with an app token that wasn't this app's, properly signed.</summary>
    public int ForgedCalls;
    /// <summary>Every installation token handed out: the token, the repositories and the permissions it was narrowed to.</summary>
    public readonly ConcurrentQueue<(string Token, string[]? Repositories, JsonObject Permissions)> Minted = new();

    /// <summary>Every git request that reached it: method, path, Authorization, body.</summary>
    public readonly ConcurrentQueue<(string Method, string Path, string Authorization, byte[] Body)> Git = new();

    static byte[] Pkt(string line) => Pkt(Encoding.UTF8.GetBytes(line));
    static byte[] Pkt(byte[] payload) => Encoding.ASCII.GetBytes((payload.Length + 4).ToString("x4")).Concat(payload).ToArray();

    FakeGitHub(WebApplication app) { _app = app; }

    // ---- repositories' files, for documents (writing together, slice 2): branches of files, as the contents, branches, refs and pulls APIs see them ----
    public sealed class Branch { public Dictionary<string, (string Text, string Sha)> Files = new(); public string Head = Sha("start"); public bool Protected; }
    /// <summary>Each repository's branches (owner/repo → branch → files), main to start with.</summary>
    public readonly ConcurrentDictionary<string, ConcurrentDictionary<string, Branch>> Branches = new();
    /// <summary>Every commit it took: repository, branch, path, message, text.</summary>
    public readonly ConcurrentQueue<(string Repository, string Branch, string Path, string Message, string Text)> Commits = new();
    /// <summary>Every pull request opened: repository, head, base, title.</summary>
    public readonly ConcurrentQueue<(string Repository, string Head, string Into, string Title)> Pulls = new();
    static string Sha(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s + Guid.NewGuid()))).ToLowerInvariant();

    /// <summary>Puts <paramref name="text"/> at <paramref name="path"/> on <paramref name="branch"/> of lumen-labs/<paramref name="repo"/>, as if
    /// someone pushed it there; returns its blob sha.</summary>
    public string Put(string repo, string branch, string path, string text, bool? protect = null)
    {
        var b = Branches.GetOrAdd($"{Organisation}/{repo}", _ => new()).GetOrAdd(branch, _ => new Branch());
        var sha = Sha(text);
        b.Files[path] = (text, sha);
        b.Head = Sha("commit");
        if (protect is { } p) b.Protected = p;
        return sha;
    }

    /// <summary>lumen-labs' issues (owner/repo#n → title, body, updated), and the comments left on them.</summary>
    public readonly ConcurrentDictionary<string, (string Title, string Body, string Updated)> Issues = new(new Dictionary<string, (string, string, string)>
    {
        ["lumen-labs/checkout-app#88"] = ("Split payments: the cent goes missing", "When an order splits, one cent can go missing.\n\n- [ ] Round each share", "2026-12-14T10:00:00Z"),
    });
    public readonly ConcurrentQueue<(string Issue, string Body)> IssueComments = new();

    bool HasToken(HttpContext ctx) => Minted.Any(m => m.Token == ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", ""));

    public static async Task<FakeGitHub> Start()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var me = new FakeGitHub(app);
        app.MapGet("/app/installations/{id:long}", (long id, HttpContext ctx) =>
            !me.FromTheApp(ctx) ? Results.Json(new { message = "Bad credentials" }, statusCode: 401)
            : id != Installation ? Results.Json(new { message = "Not Found" }, statusCode: 404)
            : Results.Json(new { id, account = new { login = Organisation, type = "Organization" } }));
        app.MapPost("/app/installations/{id:long}/access_tokens", async (long id, HttpContext ctx) =>
        {
            if (!me.FromTheApp(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            if (id != Installation) return Results.Json(new { message = "Not Found" }, statusCode: 404);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))?.AsObject() ?? new JsonObject();
            var repos = (body["repositories"] as JsonArray)?.Select(r => (string)r!).ToArray();
            if (repos?.Any(r => !Repositories.Contains(r)) == true) return Results.Json(new { message = "There is at least one repository that does not exist or is not accessible to the parent installation." }, statusCode: 422);
            var token = "ghs_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            me.Minted.Enqueue((token, repos, body["permissions"]?.AsObject() ?? new JsonObject()));
            return Results.Json(new { token, expires_at = DateTimeOffset.UtcNow.AddHours(1).ToString("yyyy-MM-ddTHH:mm:ssZ") }, statusCode: 201);
        });
        app.MapGet("/installation/repositories", (HttpContext ctx) =>
        {
            var bearer = ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", "");
            if (!me.Minted.Any(m => m.Token == bearer)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            return Results.Json(new { total_count = Repositories.Length, repositories = Repositories.Select(r => new { name = r, full_name = $"{Organisation}/{r}", @private = true, default_branch = "main" }) });
        });
        app.MapGet("/repos/{owner}/{repo}/contents/{**path}", (string owner, string repo, string path, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var branch = ctx.Request.Query["ref"].ToString();
            if (!me.Branches.TryGetValue($"{owner}/{repo}", out var bs) || !bs.TryGetValue(branch, out var b) || !b.Files.TryGetValue(Uri.UnescapeDataString(path), out var f))
                return Results.Json(new { message = "Not Found" }, statusCode: 404);
            return Results.Json(new { type = "file", sha = f.Sha, encoding = "base64", content = Convert.ToBase64String(Encoding.UTF8.GetBytes(f.Text)) });
        });
        app.MapPut("/repos/{owner}/{repo}/contents/{**path}", async (string owner, string repo, string path, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            var branch = (string)body["branch"]!; path = Uri.UnescapeDataString(path);
            if (!me.Branches.TryGetValue($"{owner}/{repo}", out var bs) || !bs.TryGetValue(branch, out var b)) return Results.Json(new { message = "Branch not found" }, statusCode: 404);
            var given = (string?)body["sha"];
            if (b.Files.TryGetValue(path, out var was) ? given != was.Sha : given is not null) return Results.Json(new { message = $"{path} does not match {given}" }, statusCode: 409);
            var text = Encoding.UTF8.GetString(Convert.FromBase64String((string)body["content"]!));
            var sha = Sha(text);
            b.Files[path] = (text, sha); b.Head = Sha("commit");
            me.Commits.Enqueue(($"{owner}/{repo}", branch, path, (string)body["message"]!, text));
            return Results.Json(new { content = new { sha, path }, commit = new { sha = b.Head } }, statusCode: 200);
        });
        app.MapGet("/repos/{owner}/{repo}/branches/{**branch}", (string owner, string repo, string branch, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            if (!me.Branches.TryGetValue($"{owner}/{repo}", out var bs) || !bs.TryGetValue(Uri.UnescapeDataString(branch), out var b)) return Results.Json(new { message = "Branch not found" }, statusCode: 404);
            return Results.Json(new { name = Uri.UnescapeDataString(branch), commit = new { sha = b.Head }, @protected = b.Protected });
        });
        app.MapPost("/repos/{owner}/{repo}/git/refs", async (string owner, string repo, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            var name = ((string)body["ref"]!)["refs/heads/".Length..];
            var bs = me.Branches.GetOrAdd($"{owner}/{repo}", _ => new());
            if (bs.ContainsKey(name)) return Results.Json(new { message = "Reference already exists" }, statusCode: 422);
            var from = bs.Values.FirstOrDefault(b => b.Head == (string?)body["sha"]) ?? new Branch();
            bs[name] = new Branch { Files = new(from.Files), Head = from.Head };
            return Results.Json(new { @ref = body["ref"]!.ToString() }, statusCode: 201);
        });
        app.MapPost("/repos/{owner}/{repo}/pulls", async (string owner, string repo, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            me.Pulls.Enqueue(($"{owner}/{repo}", (string)body["head"]!, (string)body["base"]!, (string)body["title"]!));
            var n = me.Pulls.Count;
            return Results.Json(new { number = n, html_url = $"{me.Url}/{owner}/{repo}/pull/{n}" }, statusCode: 201);
        });
        app.MapGet("/repos/{owner}/{repo}/issues/{n:int}", (string owner, string repo, int n, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            if (!me.Issues.TryGetValue($"{owner}/{repo}#{n}", out var i)) return Results.Json(new { message = "Not Found" }, statusCode: 404);
            return Results.Json(new { number = n, title = i.Title, body = i.Body, updated_at = i.Updated, state = "open", html_url = $"{me.Url}/{owner}/{repo}/issues/{n}",
                labels = new[] { new { name = "checkout" } }, assignees = new[] { new { login = "rosa" } } });
        });
        app.MapPatch("/repos/{owner}/{repo}/issues/{n:int}", async (string owner, string repo, int n, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var key = $"{owner}/{repo}#{n}";
            if (!me.Issues.TryGetValue(key, out var i)) return Results.Json(new { message = "Not Found" }, statusCode: 404);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            me.Issues[key] = (i.Title, (string?)body["body"] ?? i.Body, DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"));
            return Results.Json(new { number = n, updated_at = me.Issues[key].Updated });
        });
        app.MapPost("/repos/{owner}/{repo}/issues/{n:int}/comments", async (string owner, string repo, int n, HttpContext ctx) =>
        {
            if (!me.HasToken(ctx)) return Results.Json(new { message = "Bad credentials" }, statusCode: 401);
            var body = (await JsonNode.ParseAsync(ctx.Request.Body))!.AsObject();
            me.IssueComments.Enqueue(($"{owner}/{repo}#{n}", (string?)body["body"] ?? ""));
            return Results.Json(new { id = me.IssueComments.Count }, statusCode: 201);
        });
        // git smart HTTP for lumen-labs' repositories: it remembers what came (and with which credential) and answers as GitHub would
        app.Map("/{owner}/{repo}/{**rest}", async (string owner, string repo, string rest, HttpContext ctx) =>
        {
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms);
            me.Git.Enqueue((ctx.Request.Method, $"/{owner}/{repo}/{rest}{ctx.Request.QueryString}", ctx.Request.Headers.Authorization.ToString(), ms.ToArray()));
            if (rest == "info/refs")
            {
                var service = ctx.Request.Query["service"].ToString();
                ctx.Response.ContentType = $"application/x-{service}-advertisement";
                await ctx.Response.Body.WriteAsync(Pkt($"# service={service}\n").Concat("0000"u8.ToArray()).Concat(Pkt($"{new string('a', 40)} refs/heads/main\0report-status side-band-64k\n")).Concat("0000"u8.ToArray()).ToArray());
                return;
            }
            if (rest == "git-receive-pack")
            {
                // report-status in side band 1: every update it was sent is "ok"
                var refs = Encoding.UTF8.GetString(ms.ToArray()).Split('\n').Select(l => l.Length > 4 ? l[4..].Split('\0')[0].Split(' ') : []).Where(p => p.Length == 3).Select(p => p[2]);
                var report = Pkt("unpack ok\n").Concat(refs.SelectMany(r => Pkt($"ok {r}\n"))).Concat("0000"u8.ToArray()).ToArray();
                ctx.Response.ContentType = "application/x-git-receive-pack-result";
                await ctx.Response.Body.WriteAsync(Pkt(new byte[] { 1 }.Concat(report).ToArray()).Concat("0000"u8.ToArray()).ToArray());
                return;
            }
            ctx.Response.ContentType = "application/x-git-upload-pack-result";
            await ctx.Response.Body.WriteAsync("0008NAK\n"u8.ToArray());
        });
        await app.StartAsync();
        me.Url = app.Urls.First();
        return me;
    }

    /// <summary>The settings that point a server's GitHub kind here.</summary>
    public IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string> { ["COWORK_GITHUB__APIURL"] = Url, ["COWORK_GITHUB__WEBURL"] = Url };

    /// <summary>Whether the call carries a token signed with the app's key, issued by the app, not expired: what GitHub checks.</summary>
    bool FromTheApp(HttpContext ctx)
    {
        var parts = ctx.Request.Headers.Authorization.ToString().Replace("Bearer ", "").Split('.');
        static byte[] Un(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
        var ok = parts.Length == 3
            && _key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), Un(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            && JsonDocument.Parse(Un(parts[1])).RootElement is var claims
            && claims.GetProperty("iss").ToString() == AppId
            && claims.GetProperty("exp").GetInt64() > DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!ok) Interlocked.Increment(ref ForgedCalls);
        return ok;
    }

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); _key.Dispose(); }
}
