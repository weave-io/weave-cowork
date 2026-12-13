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
