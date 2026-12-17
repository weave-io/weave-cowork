using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CoWork.Server.Tests;

/// <summary>
/// A pretend GitHub and GitHub Copilot on a real port, for "your Copilot plan, on this machine": the server's machine is signed in (an OpenCode
/// sign-in file this makes, with <see cref="Token"/>) as alex-lumen on Copilot Business. GitHub's <c>copilot_internal/user</c> says whose it is
/// and that Copilot's API is here; that API lists two models and answers chat calls, accepting only the sign-in's token.
/// </summary>
public sealed class FakeCopilot : IAsyncDisposable
{
    public const string Token = "gho_lumen_alex_7Qx2", Login = "alex-lumen";

    readonly WebApplication _app;
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-copilot-{Guid.NewGuid():N}");
    public string Url { get; private set; } = "";
    /// <summary>The OpenCode sign-in file on "the server's machine" (absent until <see cref="SignIn"/>, or after <see cref="SignOut"/>).</summary>
    public string AuthPath => Path.Combine(_dir, "auth.json");
    /// <summary>What <c>copilot_internal/user</c> says (null: it gives no login or plan, as GitHub may for some sign-ins).</summary>
    public string? CopilotLogin = Login, CopilotPlan = "business", Sku = "copilot_for_business_seat_quota";
    /// <summary>Every call that reached it: its path and Authorization.</summary>
    public readonly ConcurrentQueue<(string Path, string Authorization)> Seen = new();

    FakeCopilot(WebApplication app) { _app = app; Directory.CreateDirectory(_dir); }

    /// <summary>This server's settings: where the sign-in is read from, and GitHub's API here.</summary>
    public IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string> { ["COWORK_COPILOT_AUTH"] = AuthPath, ["COWORK_COPILOT_GITHUB_API"] = Url };

    /// <summary>The server's machine signs in to GitHub Copilot with OpenCode (opencode auth login).</summary>
    public FakeCopilot SignIn()
    {
        File.WriteAllText(AuthPath, JsonSerializer.Serialize(new Dictionary<string, object> { ["github-copilot"] = new { type = "oauth", access = Token, refresh = Token, expires = 0 } }));
        return this;
    }
    public void SignOut() => File.Delete(AuthPath);

    bool Signed(HttpContext ctx)
    {
        var auth = ctx.Request.Headers.Authorization.ToString();
        Seen.Enqueue((ctx.Request.Path.Value ?? "", auth));
        return auth == "Bearer " + Token;
    }

    public static async Task<FakeCopilot> Start()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var me = new FakeCopilot(app);
        app.MapGet("/copilot_internal/user", (HttpContext ctx) => !me.Signed(ctx) ? Results.StatusCode(401) : Results.Json(new Dictionary<string, object?>
        {
            ["login"] = me.CopilotLogin, ["copilot_plan"] = me.CopilotPlan, ["access_type_sku"] = me.Sku, ["chat_enabled"] = true,
            ["endpoints"] = new { api = me.Url },
        }.Where(kv => kv.Value is not null).ToDictionary()));
        app.MapGet("/user", (HttpContext ctx) => !me.Signed(ctx) ? Results.StatusCode(401) : Results.Json(new { login = Login, id = 4711 }));
        app.MapGet("/models", (HttpContext ctx) => !me.Signed(ctx) ? Results.StatusCode(401)
            : Results.Json(new { data = new[] { new { id = "claude-haiku-4.5" }, new { id = "gpt-5-mini" } } }));
        app.MapPost("/chat/completions", async (HttpContext ctx) =>
        {
            if (!me.Signed(ctx)) { ctx.Response.StatusCode = 401; return; }
            ctx.Response.ContentType = "text/event-stream";
            await ctx.Response.WriteAsync("""data: {"id":"c1","choices":[{"index":0,"delta":{"role":"assistant","content":"roundTax"}}]}""" + "\n\n");
            await ctx.Response.WriteAsync("""data: {"id":"c1","choices":[{"index":0,"finish_reason":"stop","delta":{}}],"usage":{"prompt_tokens":12,"completion_tokens":2,"total_tokens":14}}""" + "\n\n");
            await ctx.Response.WriteAsync("data: [DONE]\n\n");
        });
        await app.StartAsync();
        me.Url = app.Urls.First();
        return me;
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(); await _app.DisposeAsync();
        try { Directory.Delete(_dir, true); } catch { }
    }
}
