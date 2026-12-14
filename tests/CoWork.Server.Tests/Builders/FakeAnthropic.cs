using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace CoWork.Server.Tests;

/// <summary>
/// A pretend provider that speaks Anthropic's messages API, on a real port: Lumen Labs' Anthropic account or a company's own proxy. It takes one
/// key, as <c>x-api-key</c> or as a bearer, and refuses anything else with 401 as Anthropic does. It lists two models, answers a message with
/// "roundTax" (streamed as Anthropic streams it, with the usage in <c>message_start</c> and <c>message_delta</c>: 1,820 tokens in, 340 out),
/// counts tokens, and remembers every request that reached it.
/// </summary>
public sealed class FakeAnthropic : IAsyncDisposable
{
    public static readonly string[] Models = ["claude-haiku-4-5", "claude-sonnet-5-5"];

    /// <summary>One request as it arrived: its method, path and query, the headers that matter, and its body.</summary>
    public sealed record Request(string Method, string PathAndQuery, string? Authorization, string? ApiKey, string? Beta, string? Version, string Body);

    readonly WebApplication _app;
    readonly string _key;
    /// <summary>The address to add it at: the API's root, without /v1, as ANTHROPIC_BASE_URL takes it.</summary>
    public string BaseUrl { get; private set; } = "";
    public readonly ConcurrentQueue<Request> Seen = new();
    /// <summary>The message requests (POST /v1/messages) that reached it.</summary>
    public IEnumerable<Request> Messages => Seen.Where(r => r.Method == "POST" && r.PathAndQuery.StartsWith("/v1/messages") && !r.PathAndQuery.Contains("count_tokens"));

    FakeAnthropic(WebApplication app, string key) { _app = app; _key = key; }

    bool Allowed(HttpContext ctx) =>
        ctx.Request.Headers["x-api-key"].ToString() == _key || ctx.Request.Headers.Authorization.ToString() == "Bearer " + _key;

    static IResult Refused() => Results.Json(new { type = "error", error = new { type = "authentication_error", message = "invalid x-api-key" } }, statusCode: 401);

    async Task<string> Remember(HttpContext ctx)
    {
        var body = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
        var h = ctx.Request.Headers;
        Seen.Enqueue(new Request(ctx.Request.Method, ctx.Request.Path + ctx.Request.QueryString, h.Authorization.ToString() is { Length: > 0 } a ? a : null,
            h["x-api-key"].ToString() is { Length: > 0 } k ? k : null, h["anthropic-beta"].ToString() is { Length: > 0 } b ? b : null,
            h["anthropic-version"].ToString() is { Length: > 0 } v ? v : null, body));
        return body;
    }

    /// <param name="key">The one key it takes.</param>
    public static async Task<FakeAnthropic> Start(string key)
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        var app = b.Build();
        var me = new FakeAnthropic(app, key);
        app.MapGet("/v1/models", async (HttpContext ctx) =>
        {
            await me.Remember(ctx);
            if (!me.Allowed(ctx)) return Refused();
            return Results.Json(new { data = Models.Select(id => new { type = "model", id, display_name = id }), has_more = false, first_id = Models[0], last_id = Models[^1] });
        });
        app.MapPost("/v1/messages/count_tokens", async (HttpContext ctx) =>
        {
            await me.Remember(ctx);
            return me.Allowed(ctx) ? Results.Json(new { input_tokens = 42 }) : Refused();
        });
        app.MapPost("/v1/messages", async (HttpContext ctx) =>
        {
            var body = JsonNode.Parse(await me.Remember(ctx));
            if (!me.Allowed(ctx)) { await Refused().ExecuteAsync(ctx); return; }
            var model = (string?)body?["model"] ?? Models[0];
            if (body?["stream"] is JsonValue s && s.TryGetValue<bool>(out var stream) && stream)
            {
                ctx.Response.ContentType = "text/event-stream";
                foreach (var (type, data) in new[]
                {
                    ("message_start", """{"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"MODEL","content":[],"stop_reason":null,"usage":{"input_tokens":1500,"cache_creation_input_tokens":200,"cache_read_input_tokens":120,"output_tokens":1}}}""".Replace("MODEL", model)),
                    ("content_block_start", """{"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"round"}}"""),
                    ("content_block_delta", """{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"Tax"}}"""),
                    ("content_block_stop", """{"type":"content_block_stop","index":0}"""),
                    ("message_delta", """{"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":340}}"""),
                    ("message_stop", """{"type":"message_stop"}"""),
                })
                { await ctx.Response.WriteAsync($"event: {type}\ndata: {data}\n\n"); await ctx.Response.Body.FlushAsync(); }
                return;
            }
            await Results.Json(new
            {
                id = "msg_1", type = "message", role = "assistant", model, content = new[] { new { type = "text", text = "roundTax" } },
                stop_reason = "end_turn", usage = new { input_tokens = 1820, output_tokens = 340 },
            }).ExecuteAsync(ctx);
        });
        await app.StartAsync();
        me.BaseUrl = app.Urls.First();
        return me;
    }

    public async ValueTask DisposeAsync() { await _app.StopAsync(); await _app.DisposeAsync(); }
}
