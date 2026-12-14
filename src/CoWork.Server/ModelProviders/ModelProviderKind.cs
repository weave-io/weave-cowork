using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server;

// Model providers (docs/architecture/model/proposals/model-providers.c4, docs/build/model-providers.md): the accounts the model gateway forwards a
// sandbox's model calls to. An admin adds any number in Server settings → Models, each of one model provider kind. Every kind is a plug-in behind
// IModelProviderKind: which gateway APIs it serves, how to check it (list its models, send one tiny message), and how to forward a call with its
// key. Nothing outside a kind's own class knows how a vendor wants to be called.

/// <summary>The APIs the gateway speaks to a harness. A harness profile needs one; a provider's kind serves some. The gateway never translates
/// between them (decided 14 December 2026).</summary>
public static class GatewayApis
{
    public const string AnthropicMessages = "anthropic-messages", OpenAiChat = "openai-chat";

    public static string Label(string api) => api == AnthropicMessages ? "Anthropic's messages API" : "OpenAI's chat API";
}

/// <summary>Where a provider is called and with which key, once its kind has worked it out (Copilot's address is asked of GitHub).</summary>
public sealed record ProviderAccess(string BaseUrl, string Key);

/// <summary>What a check found: whether the provider works, what it said when it didn't (in its own words), its models, and the model the tiny
/// message went to.</summary>
public sealed record ProviderCheck(bool Works, string? Error, IReadOnlyList<string> Models, string? Model)
{
    public static ProviderCheck Failed(string error) => new(false, error, [], null);
}

/// <summary>One call through the gateway: the API it came in, the path under <c>/gateway/v1/</c> (<c>chat/completions</c>, <c>messages</c>,
/// <c>messages/count_tokens</c>), the query as it came (<c>?beta=true</c>), the body, and the headers the harness sent.</summary>
public sealed record GatewayCall(string Api, string Path, string Query, JsonObject Body, IHeaderDictionary Headers);

/// <summary>Why a kind couldn't do something, in words an admin can act on.</summary>
public sealed class ModelProviderException(string message) : Exception(message);

/// <summary>One kind of model provider. Built in: Anthropic, OpenAI, an Anthropic-compatible address, an OpenAI-compatible address, and GitHub
/// Copilot on this machine (until CoWork is a GitHub App).</summary>
public interface IModelProviderKind
{
    /// <summary>Its stored name: <c>anthropic</c>, <c>openai-compatible</c>, … (never changes).</summary>
    string Id { get; }
    /// <summary>What people read: "Anthropic", "OpenAI-compatible address".</summary>
    string Label { get; }
    /// <summary>The gateway APIs it serves (<see cref="GatewayApis"/>).</summary>
    IReadOnlyList<string> Apis { get; }
    /// <summary>Whether an admin gives its address (an "…-compatible address"); otherwise the vendor's own is used.</summary>
    bool NeedsAddress { get; }
    /// <summary>Whether it's called with a key the admin gives (Copilot on this machine reads its sign-in instead).</summary>
    bool NeedsKey { get; }
    /// <summary>Whether that key must be given: an address may take none (a model on your own machine).</summary>
    bool KeyRequired { get; }

    /// <summary>Where to call it and with which key, from what the admin entered.</summary>
    Task<ProviderAccess> Access(string? baseUrl, string? key, CancellationToken ct);
    /// <summary>Lists its models, then sends one tiny message to one of them. Never throws: a failure is in the check, in the provider's words.</summary>
    Task<ProviderCheck> Check(ProviderAccess access, CancellationToken ct);
    /// <summary>The upstream request for one gateway call, with this provider's key.</summary>
    HttpRequestMessage Forward(ProviderAccess access, GatewayCall call);
}

/// <summary>The kinds the server knows, by id.</summary>
public sealed class ModelProviderKinds(IEnumerable<IModelProviderKind> kinds)
{
    private readonly Dictionary<string, IModelProviderKind> _byId = kinds.ToDictionary(k => k.Id);
    public IReadOnlyCollection<IModelProviderKind> All => _byId.Values;
    public IModelProviderKind? Get(string? id) => id is not null && _byId.TryGetValue(id, out var k) ? k : null;

    /// <summary>The built-in kinds, sharing one HTTP client. <paramref name="cfg"/> may move Anthropic's and OpenAI's own APIs elsewhere
    /// (COWORK_ANTHROPIC_API, COWORK_OPENAI_API: tests, or a company's egress gateway in front of them).</summary>
    public static IEnumerable<IModelProviderKind> BuiltIn(HttpClient http, ILogger log, IConfiguration? cfg = null) =>
    [
        new AnthropicKind(http, compatible: false, cfg?["COWORK_ANTHROPIC_API"]), new AnthropicKind(http, compatible: true),
        new OpenAiKind(http, compatible: false, cfg?["COWORK_OPENAI_API"]), new OpenAiKind(http, compatible: true),
        new CopilotKind(http, log),
    ];
}

/// <summary>What every kind does the same way: a check lists the models, then sends one tiny message, and says what went wrong in the
/// provider's own words.</summary>
public abstract class ModelProviderKind(HttpClient http) : IModelProviderKind
{
    protected readonly HttpClient Http = http;
    public abstract string Id { get; }
    public abstract string Label { get; }
    public abstract IReadOnlyList<string> Apis { get; }
    public virtual bool NeedsAddress => false;
    public virtual bool NeedsKey => true;
    public virtual bool KeyRequired => NeedsKey && !NeedsAddress;

    public abstract Task<ProviderAccess> Access(string? baseUrl, string? key, CancellationToken ct);
    public abstract HttpRequestMessage Forward(ProviderAccess access, GatewayCall call);

    /// <summary>The request that lists its models.</summary>
    protected abstract HttpRequestMessage ModelsRequest(ProviderAccess access);
    /// <summary>Its models' ids, from the listing's body.</summary>
    protected virtual IReadOnlyList<string> ModelIds(JsonNode? listing) =>
        (listing?["data"] as JsonArray ?? [])
            .Select(m => (string?)m?["id"]).OfType<string>().Where(id => id.Length > 0).Distinct().ToList();
    /// <summary>The tiny message: one token's answer to "hi".</summary>
    protected abstract HttpRequestMessage PingRequest(ProviderAccess access, string model);
    /// <summary>Which models to send the tiny message to, in order: the small ones first.</summary>
    protected virtual IEnumerable<string> PingCandidates(IReadOnlyList<string> models) =>
        models.Where(m => m.Contains("haiku") || m.Contains("mini")).OrderByDescending(m => m, StringComparer.Ordinal).Concat(models).Distinct().Take(3);

    public async Task<ProviderCheck> Check(ProviderAccess access, CancellationToken ct)
    {
        IReadOnlyList<string> models;
        try
        {
            using var req = ModelsRequest(access);
            using var res = await Http.SendAsync(req, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) return ProviderCheck.Failed(Said(access.BaseUrl, res.StatusCode, body));
            models = ModelIds(Parse(body));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        { return ProviderCheck.Failed($"{access.BaseUrl} couldn't be reached: {e.Message}"); }
        if (models.Count == 0) return ProviderCheck.Failed($"{access.BaseUrl} answered, but listed no models.");

        string? firstError = null;
        foreach (var model in PingCandidates(models))
        {
            try
            {
                using var req = PingRequest(access, model);
                using var res = await Http.SendAsync(req, ct);
                if (res.IsSuccessStatusCode) return new ProviderCheck(true, null, models, model);
                var error = Said(access.BaseUrl, res.StatusCode, await res.Content.ReadAsStringAsync(ct), model);
                if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return new ProviderCheck(false, error, models, model);
                firstError ??= error;               // that model may not be served: try the next
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            { return new ProviderCheck(false, $"{access.BaseUrl} couldn't be reached: {e.Message}", models, model); }
        }
        return new ProviderCheck(false, firstError, models, null);
    }

    /// <summary>"http://…:8317 said 401 Unauthorized: it doesn't accept this key." Other answers carry the provider's own message.</summary>
    protected static string Said(string address, HttpStatusCode status, string body, string? model = null)
    {
        var code = $"{(int)status} {ReasonOf(status)}";
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return $"{address} said {code}: it doesn't accept this key.";
        var message = ErrorMessage(body);
        var about = model is null ? "" : $" (to {model})";
        return message is null ? $"{address} said {code}{about}." : $"{address} said {code}{about}: {message}";
    }

    static string ReasonOf(HttpStatusCode s) => s switch
    {
        HttpStatusCode.NotFound => "Not Found", HttpStatusCode.BadRequest => "Bad Request", HttpStatusCode.TooManyRequests => "Too Many Requests",
        HttpStatusCode.InternalServerError => "Internal Server Error", HttpStatusCode.BadGateway => "Bad Gateway", HttpStatusCode.ServiceUnavailable => "Service Unavailable",
        _ => s.ToString(),
    };

    /// <summary>The message in an error body, as Anthropic (<c>{"error":{"message"}}</c>), OpenAI (the same) or a plain-text answer gives it.</summary>
    static string? ErrorMessage(string body)
    {
        var node = Parse(body);
        var m = (string?)(node?["error"] is JsonObject err ? err["message"] : node?["error"] is JsonValue v ? v : node?["message"]);
        if (string.IsNullOrWhiteSpace(m) && node is null && !string.IsNullOrWhiteSpace(body)) m = body;
        if (string.IsNullOrWhiteSpace(m)) return null;
        m = m.Trim();
        return m.Length > 300 ? m[..300] + "…" : m;
    }

    protected static JsonNode? Parse(string body) { try { return JsonNode.Parse(body); } catch { return null; } }

    protected static HttpRequestMessage Json(HttpMethod method, string url, JsonNode? body)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        req.Headers.TryAddWithoutValidation("User-Agent", "cowork-gateway/0.1");
        return req;
    }

    protected static string Address(string? baseUrl, string kind)
    {
        var url = (baseUrl ?? "").Trim().TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https"))
            throw new ModelProviderException($"Add the {kind}'s address, like https://ai-proxy.example.com.");
        return url;
    }
}

/// <summary>Anthropic, with a key from the Anthropic Console, or any address that speaks Anthropic's messages API (a company's own gateway or
/// proxy, a cloud's model service). The address is the API's root, without <c>/v1</c>, as <c>ANTHROPIC_BASE_URL</c> is.</summary>
public sealed class AnthropicKind(HttpClient http, bool compatible, string? api = null) : ModelProviderKind(http)
{
    /// <summary>Anthropic's own API.</summary>
    public const string DefaultApi = "https://api.anthropic.com";
    readonly string _api = string.IsNullOrWhiteSpace(api) ? DefaultApi : api;
    const string Version = "2023-06-01";

    public override string Id => compatible ? "anthropic-compatible" : "anthropic";
    public override string Label => compatible ? "Anthropic-compatible address" : "Anthropic";
    public override IReadOnlyList<string> Apis => [GatewayApis.AnthropicMessages];
    public override bool NeedsAddress => compatible;

    public override Task<ProviderAccess> Access(string? baseUrl, string? key, CancellationToken ct)
    {
        var url = compatible ? Address(baseUrl, "Anthropic-compatible address") : _api.TrimEnd('/');
        if (url.EndsWith("/v1")) url = url[..^3];             // people paste the /v1 they see in examples; the API's paths add it
        return Task.FromResult(new ProviderAccess(url, key ?? ""));
    }

    /// <summary>Anthropic takes the key as <c>x-api-key</c>. An address that only says it speaks the API may want it as a bearer instead (as
    /// Claude Code sends <c>ANTHROPIC_AUTH_TOKEN</c>), so it gets both.</summary>
    void Authorize(HttpRequestMessage req, ProviderAccess a)
    {
        if (a.Key.Length == 0) return;
        req.Headers.TryAddWithoutValidation("x-api-key", a.Key);
        if (compatible) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a.Key);
    }

    protected override HttpRequestMessage ModelsRequest(ProviderAccess a)
    {
        var req = Json(HttpMethod.Get, a.BaseUrl + "/v1/models?limit=1000", null);
        Authorize(req, a);
        req.Headers.TryAddWithoutValidation("anthropic-version", Version);
        return req;
    }

    protected override HttpRequestMessage PingRequest(ProviderAccess a, string model)
    {
        var req = Json(HttpMethod.Post, a.BaseUrl + "/v1/messages", new JsonObject
        {
            ["model"] = model, ["max_tokens"] = 1, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hi" }),
        });
        Authorize(req, a);
        req.Headers.TryAddWithoutValidation("anthropic-version", Version);
        return req;
    }

    /// <summary>The call as the harness made it, to the same path with the same query (<c>?beta=true</c>), with this provider's key instead of
    /// the thread token, and Anthropic's version and beta headers passed through unchanged (Claude Code's beta list is long, and each matters).</summary>
    public override HttpRequestMessage Forward(ProviderAccess a, GatewayCall call)
    {
        var req = Json(HttpMethod.Post, a.BaseUrl + "/v1/" + call.Path + call.Query, call.Body);
        Authorize(req, a);
        req.Headers.TryAddWithoutValidation("anthropic-version", call.Headers["anthropic-version"].ToString() is { Length: > 0 } v ? v : Version);
        if (call.Headers["anthropic-beta"].ToString() is { Length: > 0 } beta) req.Headers.TryAddWithoutValidation("anthropic-beta", beta);
        return req;
    }
}

/// <summary>OpenAI, with a key from the OpenAI platform, or any address that speaks OpenAI's chat API (OpenRouter, a model on your own machine).
/// The address includes <c>/v1</c> (https://openrouter.ai/api/v1), as OpenAI's clients take it.</summary>
public sealed class OpenAiKind(HttpClient http, bool compatible, string? api = null) : ModelProviderKind(http)
{
    /// <summary>OpenAI's own API.</summary>
    public const string DefaultApi = "https://api.openai.com/v1";
    readonly string _api = string.IsNullOrWhiteSpace(api) ? DefaultApi : api;

    public override string Id => compatible ? Gateway.OpenAiCompatible : "openai";
    public override string Label => compatible ? "OpenAI-compatible address" : "OpenAI";
    public override IReadOnlyList<string> Apis => [GatewayApis.OpenAiChat];
    public override bool NeedsAddress => compatible;

    public override Task<ProviderAccess> Access(string? baseUrl, string? key, CancellationToken ct) =>
        Task.FromResult(new ProviderAccess(compatible ? Address(baseUrl, "OpenAI-compatible address") : _api.TrimEnd('/'), key ?? ""));

    void Authorize(HttpRequestMessage req, ProviderAccess a)
    {
        if (a.Key.Length > 0) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a.Key);
    }

    protected override HttpRequestMessage ModelsRequest(ProviderAccess a) { var r = Json(HttpMethod.Get, a.BaseUrl + "/models", null); Authorize(r, a); return r; }

    protected override HttpRequestMessage PingRequest(ProviderAccess a, string model)
    {
        var r = Json(HttpMethod.Post, a.BaseUrl + "/chat/completions", new JsonObject
        {
            ["model"] = model, ["max_tokens"] = 1, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hi" }),
        });
        Authorize(r, a);
        return r;
    }

    public override HttpRequestMessage Forward(ProviderAccess a, GatewayCall call)
    {
        var r = Json(HttpMethod.Post, a.BaseUrl + "/" + call.Path, call.Body);
        Authorize(r, a);
        return r;
    }
}

/// <summary>
/// GitHub Copilot signed in on the server's own machine, for a server only its owner uses (it goes once CoWork is a GitHub App, decided
/// 14 December 2026). The server reads the GitHub sign-in OpenCode keeps (<c>~/.local/share/opencode/auth.json</c>, read only) and calls Copilot
/// the way OpenCode 2.4.1 does: the GitHub token as the bearer, Copilot's API address from <c>copilot_internal/user</c>.
/// </summary>
public sealed class CopilotKind(HttpClient http, ILogger log) : ModelProviderKind(http)
{
    const string CopilotApiVersion = "2026-08-01";          // what OpenCode 2.4.1 sends
    private (string TokenHash, string Api, DateTime At)? _api;

    public override string Id => Gateway.Copilot;
    public override string Label => "GitHub Copilot on this machine";
    public override IReadOnlyList<string> Apis => [GatewayApis.OpenAiChat];
    public override bool NeedsKey => false;

    public override async Task<ProviderAccess> Access(string? baseUrl, string? key, CancellationToken ct)
    {
        var gh = Gateway.CopilotGitHubToken() ?? throw new ModelProviderException("This machine isn't signed in to GitHub Copilot in OpenCode (opencode auth login).");
        return new ProviderAccess(await CopilotApi(gh, ct), gh);
    }

    /// <summary>Copilot's API address for this sign-in (an individual, business or enterprise plan each have their own), asked once an hour.</summary>
    async Task<string> CopilotApi(string gh, CancellationToken ct)
    {
        var hash = Tokens.Hash(gh);
        if (_api is { } cached && cached.TokenHash == hash && DateTime.UtcNow - cached.At < TimeSpan.FromHours(1)) return cached.Api;
        var api = "https://api.githubcopilot.com";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, Gateway.GitHubApi.TrimEnd('/') + "/copilot_internal/user");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", gh);
            req.Headers.TryAddWithoutValidation("User-Agent", "cowork-gateway/0.1");
            req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2025-04-01");
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var res = await Http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode && JsonNode.Parse(await res.Content.ReadAsStringAsync(ct))?["endpoints"]?["api"] is JsonValue v && v.TryGetValue<string>(out var a) && a.Length > 0) api = a.TrimEnd('/');
        }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning("couldn't ask GitHub where Copilot's API is ({Message}); using {Api}", e.Message, api); }
        _api = (hash, api, DateTime.UtcNow);
        return api;
    }

    HttpRequestMessage Copilot(HttpMethod method, ProviderAccess a, string path, JsonNode? body, string initiator)
    {
        var r = Json(method, a.BaseUrl + "/" + path, body);
        r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", a.Key);
        r.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", CopilotApiVersion);
        r.Headers.TryAddWithoutValidation("Openai-Intent", "conversation-edits");
        r.Headers.TryAddWithoutValidation("x-initiator", initiator);
        return r;
    }

    protected override HttpRequestMessage ModelsRequest(ProviderAccess a) => Copilot(HttpMethod.Get, a, "models", null, "user");

    protected override HttpRequestMessage PingRequest(ProviderAccess a, string model) => Copilot(HttpMethod.Post, a, "chat/completions", new JsonObject
    {
        ["model"] = model, ["max_tokens"] = 1, ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = "hi" }),
    }, "user");

    /// <summary>As OpenCode 2.4.1 calls Copilot: an agent's follow-up (a tool result, not a person's message) is marked as the agent's.</summary>
    public override HttpRequestMessage Forward(ProviderAccess a, GatewayCall call)
    {
        var last = (call.Body["messages"] as JsonArray)?.LastOrDefault();
        return Copilot(HttpMethod.Post, a, call.Path, call.Body, (string?)last?["role"] == "user" ? "user" : "agent");
    }
}
