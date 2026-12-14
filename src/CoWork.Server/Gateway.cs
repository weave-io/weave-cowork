using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A thread token as the server knows it: which sandbox, agent, project and thread it speaks for.</summary>
public sealed class ThreadTokenRow
{
    public long SandboxId { get; set; }
    public long AgentId { get; set; }
    public long? ProjectId { get; set; }
    public long ThreadId { get; set; }
}

public static class ThreadTokens
{
    /// <summary>A thread token that still works: not revoked, its agent not removed.</summary>
    public static ThreadTokenRow? Find(SqliteConnection c, string hash) =>
        c.QueryFirstOrDefault<ThreadTokenRow>(@"SELECT t.sandbox_id, t.agent_id, t.project_id, t.thread_id FROM thread_tokens t JOIN members m ON m.id=t.agent_id
            WHERE t.token_hash=@hash AND t.revoked_at IS NULL AND m.removed=0", new { hash });
}

/// <summary>
/// The model gateway (docs/architecture/provisioning.html, steps 10 and 11): an endpoint in the server that speaks the APIs harnesses use. A sandbox's
/// harness uses its thread token as the API key; the gateway checks it, forwards the call to the model provider of the thread's agent (Agents'
/// models, its own view) with that provider's key, through the provider's kind (<see cref="IModelProviderKind"/>), streams the answer back as
/// it comes, and records what the call used against the thread (`ModelUsageRecorded`, in the turn it belongs to). No key ever leaves the server.
/// </summary>
public sealed class Gateway
{
    public const string OpenAiCompatible = "openai-compatible", Copilot = "github-copilot";
    private readonly Db _db;
    private readonly IEventStore _store;
    private readonly ILogger<Gateway> _log;
    private readonly ModelProviders _providers;
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>Where GitHub's API is (tests point it elsewhere).</summary>
    public static string GitHubApi = "https://api.github.com";

    public Gateway(Db db, IEventStore store, ModelProviders providers, ILogger<Gateway> log) { _db = db; _store = store; _providers = providers; _log = log; }

    public static void Map(WebApplication app)
    {
        app.MapPost("/gateway/v1/chat/completions", (HttpContext ctx, Gateway g) => g.Chat(ctx));
        app.MapGet("/gateway/v1/models", (HttpContext ctx, Gateway g) => g.Models(ctx));
    }

    /// <summary>Where the Copilot sign-in is read from: COWORK_COPILOT_AUTH, else OpenCode's data folder of the user the server runs as.</summary>
    public static string CopilotAuthPath()
    {
        var own = Environment.GetEnvironmentVariable("COWORK_COPILOT_AUTH");
        if (!string.IsNullOrEmpty(own)) return own;
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = string.IsNullOrEmpty(xdg) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share") : xdg;
        return Path.Combine(data, "opencode", "auth.json");
    }

    /// <summary>The GitHub token of the Copilot sign-in, or null when this machine isn't signed in.</summary>
    public static string? CopilotGitHubToken()
    {
        try
        {
            var path = CopilotAuthPath();
            if (!File.Exists(path)) return null;
            var node = JsonNode.Parse(File.ReadAllText(path))?["github-copilot"];
            return (string?)node?["refresh"] is { Length: > 0 } r ? r : (string?)node?["access"];
        }
        catch { return null; }
    }

    private ThreadTokenRow? Caller(HttpContext ctx)
    {
        var h = ctx.Request.Headers.Authorization.ToString();
        var token = h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : ctx.Request.Headers["x-api-key"].ToString();
        if (string.IsNullOrEmpty(token)) return null;
        using var c = _db.Open();
        return ThreadTokens.Find(c, Tokens.Hash(token));
    }

    private static IResult Refuse(int status, string message) => Results.Json(new { error = new { message, type = "cowork_gateway" } }, statusCode: status);

    private IResult Models(HttpContext ctx)
    {
        if (Caller(ctx) is not { } t) return Refuse(401, "This gateway takes a sandbox's thread token as its API key.");
        string? model;
        using (var c = _db.Open()) model = ModelProviders.ForAgent(c, t.AgentId).Model;
        return Results.Ok(new { @object = "list", data = model is null ? Array.Empty<object>() : new object[] { new { id = model, @object = "model", owned_by = "cowork" } } });
    }

    /// <summary>Where a thread's agent's calls go: its provider's kind and how to reach it, or why they can't go anywhere (and the status).</summary>
    private sealed record Upstream(long ProviderId, IModelProviderKind Kind, ProviderAccess Access);

    private async Task<(Upstream? Up, int Status, string? Why)> Resolve(ThreadTokenRow t, string api, CancellationToken ct)
    {
        ModelProviderRow? provider; SecretRead key;
        using (var c = _db.Open())
        {
            provider = ModelProviders.ForAgent(c, t.AgentId).Provider;
            key = provider is null ? SecretRead.None : _providers.Key(c, provider.Id);
        }
        if (provider is null || _providers.Kinds.Get(provider.Kind) is not { } kind)
            return (null, 503, "No model provider is set up for this agent. An admin adds one in Server settings → Models.");
        if (!kind.Apis.Contains(api))
            return (null, 400, $"This agent's model provider, {provider.DisplayName}, doesn't speak {GatewayApis.Label(api)}.");
        if (kind.NeedsKey && key.Unreadable)
        {
            _log.LogWarning("thread {Thread} asked for a model, but model provider {Provider}'s key can't be read with this server's key ring", t.ThreadId, provider.Id);
            return (null, 503, "The model provider's key can't be read on this server: the key ring it was saved with was lost or replaced. An admin enters the key again in Server settings → Models.");
        }
        try { return (new Upstream(provider.Id, kind, await kind.Access(provider.BaseUrl, key.Value, ct)), 200, null); }
        catch (ModelProviderException e) { return (null, 503, e.Message); }
    }

    private async Task Chat(HttpContext ctx)
    {
        var ct = ctx.RequestAborted;
        if (Caller(ctx) is not { } t) { await Refuse(401, "This gateway takes a sandbox's thread token as its API key.").ExecuteAsync(ctx); return; }
        JsonObject body;
        try { body = (await JsonNode.ParseAsync(ctx.Request.Body, cancellationToken: ct))!.AsObject(); }
        catch { await Refuse(400, "The body isn't a chat completion request.").ExecuteAsync(ctx); return; }
        // the project's budget, before the call: a thread or a month at its cap gets no more model calls, and the thread says why
        if (t.ProjectId is { } project)
        {
            Budgets.Reached? reached;
            using (var c = _db.Open()) reached = Budgets.Check(c, t.ThreadId, project, Db.Now());
            if (reached is not null)
            {
                RecordReached(t, project, reached);
                await Results.Json(new { error = new { message = reached.Text, type = "budget_exceeded", code = "budget_exceeded" } }, statusCode: 402).ExecuteAsync(ctx);
                return;
            }
        }
        var (up, status, why) = await Resolve(t, GatewayApis.OpenAiChat, ct);
        if (up is null) { await Refuse(status, why!).ExecuteAsync(ctx); return; }

        var stream = body["stream"] is JsonValue sv && sv.TryGetValue<bool>(out var st) && st;
        if (stream)
        {
            // ask for the usage in the last chunk, so the call can be counted
            var opts = body["stream_options"] as JsonObject ?? new JsonObject();
            opts["include_usage"] = true; body["stream_options"] = opts;
        }
        var model = (string?)body["model"];
        using var req = up.Kind.Forward(up.Access, new GatewayCall(GatewayApis.OpenAiChat, "chat/completions", "", body, ctx.Request.Headers));

        HttpResponseMessage res;
        try { res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { await Refuse(502, "The model provider couldn't be reached: " + e.Message).ExecuteAsync(ctx); return; }
        using (res)
        {
            ctx.Response.StatusCode = (int)res.StatusCode;
            ctx.Response.ContentType = res.Content.Headers.ContentType?.ToString() ?? (stream ? "text/event-stream" : "application/json");
            ctx.Response.Headers.CacheControl = "no-cache";
            JsonNode? usage = null;
            await using var from = await res.Content.ReadAsStreamAsync(ct);
            if (stream && res.IsSuccessStatusCode)
            {
                // pass the server-sent events through line by line as they arrive, and keep the last usage seen
                using var reader = new StreamReader(from, Encoding.UTF8);
                string? line;
                while ((line = await reader.ReadLineAsync(ct)) is not null)
                {
                    await ctx.Response.WriteAsync(line + "\n", ct);
                    if (line.Length == 0) await ctx.Response.Body.FlushAsync(ct);
                    else if (line.StartsWith("data:") && line.Contains("\"usage\""))
                        try { if (JsonNode.Parse(line[5..].Trim())?["usage"] is JsonObject u) usage = u; } catch { /* not JSON: pass it on */ }
                }
                await ctx.Response.Body.FlushAsync(ct);
            }
            else
            {
                using var ms = new MemoryStream();
                await from.CopyToAsync(ms, ct);
                if (res.IsSuccessStatusCode) try { usage = JsonNode.Parse(ms.ToArray())?["usage"]; } catch { }
                ms.Position = 0;
                await ms.CopyToAsync(ctx.Response.Body, ct);
            }
            if (res.IsSuccessStatusCode) Record(t, up.ProviderId, model, usage);
            else _log.LogWarning("the model provider said {Status} for thread {Thread}", (int)res.StatusCode, t.ThreadId);
        }
    }

    /// <summary>The thread says once per turn that it stopped at a cap (`BudgetReached`, a notice with a Raise button for leads).</summary>
    private void RecordReached(ThreadTokenRow t, long project, Budgets.Reached r)
    {
        try
        {
            _store.Append(ctx =>
            {
                var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = t.ThreadId, a = t.AgentId }).FirstOrDefault();
                var stream = $"thread-{t.ThreadId}";
                if (turn.Turn is not null && ctx.Scalar<int>("SELECT COUNT(*) FROM events WHERE stream_id=@stream AND type='BudgetReached' AND correlation=@c", new { stream, c = turn.Turn }) > 0)
                    return Array.Empty<NewEvent>();
                var leads = ctx.Query<long>("SELECT member_id FROM project_members WHERE project_id=@project AND role='lead' ORDER BY member_id", new { project }).ToArray();
                return new[] { new NewEvent(stream, "BudgetReached", new
                {
                    agentId = t.AgentId, projectId = project, channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = t.ThreadId }),
                    postId = ctx.NextId("posts"), scope = r.Scope, unit = r.Unit, limit = r.Limit, used = r.Used, text = r.Text, leadIds = leads,
                }, t.AgentId, turn.Behalf, turn.Turn) };
            });
        }
        catch (Exception e) { _log.LogWarning(e, "couldn't record a budget stop for thread {Thread}", t.ThreadId); }
    }

    /// <summary>One call, counted against the thread and the turn it belongs to (the one in flight, else the thread's last), for whoever asked.</summary>
    private void Record(ThreadTokenRow t, long providerId, string? model, JsonNode? usage)
    {
        long? Num(string k) => usage?[k] is JsonValue v && v.TryGetValue<long>(out var n) ? n : null;
        double? cost = usage?["cost"] is JsonValue cv && cv.TryGetValue<double>(out var d) ? d : null;
        try
        {
            _store.Append(ctx =>
            {
                var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = t.ThreadId, a = t.AgentId }).FirstOrDefault();
                if (turn.Turn is null)
                    turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT correlation, on_behalf_of FROM events WHERE stream_id=@s AND type='TurnStarted' AND json_extract(data,'$.agentId')=@a ORDER BY position DESC LIMIT 1",
                        new { s = $"thread-{t.ThreadId}", a = t.AgentId }).FirstOrDefault();
                return new[] { new NewEvent($"thread-{t.ThreadId}", "ModelUsageRecorded", new
                {
                    agentId = t.AgentId, sandboxId = t.SandboxId, projectId = t.ProjectId, providerId, model,
                    promptTokens = Num("prompt_tokens"), completionTokens = Num("completion_tokens"), totalTokens = Num("total_tokens"), cost,
                }, t.AgentId, turn.Behalf, turn.Turn ?? "between-turns") };
            });
        }
        catch (Exception e) { _log.LogWarning(e, "couldn't record a model call for thread {Thread}", t.ThreadId); }
    }
}
