using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>Where a tool's kind finds the tool, from configuration: its OAuth authorize page and token endpoint, and its hosted MCP server.
/// <see cref="AuthorizeExtras"/> are what the tool's authorize page needs besides OAuth's own (Linear's <c>actor=app</c>).</summary>
public sealed record McpKindOptions(string Id, string Name, string Description, string AuthorizeUrl, string TokenUrl, string McpUrl, string Scopes,
    IReadOnlyDictionary<string, string> AuthorizeExtras);

/// <summary>What one tool's kind adds to the MCP kind: how the company's account is named, what it reaches, and how the tool's calls and results
/// name a resource. Everything about one tool is in its own file (Linear's is <see cref="LinearTool"/>).</summary>
public interface IToolSpecifics
{
    (string One, string Many) ResourceNoun { get; }
    string SetupNote { get; }
    string Summary(ConnectionRow connection);
    /// <summary>The account <paramref name="token"/> acts in (a workspace): its name and the tool's id for it.</summary>
    Task<(string Account, string ExternalId)> AccountAsync(HttpClient http, string token, CancellationToken ct);
    /// <summary>What <paramref name="token"/> reaches: its resources (a Linear team: id, name, key).</summary>
    Task<IReadOnlyList<Resource>> ReachAsync(HttpClient http, string token, CancellationToken ct);
    ToolCallScope Scope(ToolCall call);
    Resource? Resolve(string named, IReadOnlyList<Resource> reach);
    JsonObject Attribute(ToolCall call, string line);
    string Describe(ToolCall call);
    string? Text(ToolCall call);
    string Done(ToolCall call);
    FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead);
}

/// <summary>
/// The MCP kind (Connections; decision 7): one kind for every tool with a hosted MCP server and OAuth, its addresses from configuration and the
/// tool's specifics from <see cref="IToolSpecifics"/>. An admin sets it up once with the company's OAuth application for the tool (its client
/// id, and its client secret, encrypted); connecting sends the admin to the tool's authorize page, where the application is installed in the
/// company's workspace and acts as itself (Linear: <c>actor=app</c>), never as the person who connected it. The tool hands back a refresh token,
/// which is the connection's own secret (<see cref="ConnectionSecrets"/>); each access token, valid for a day or so, comes from it, and the tool
/// replaces the refresh token each time it is used.
/// </summary>
public sealed class McpConnectionKind(McpKindOptions options, IToolSpecifics tool, ConnectionSecrets secrets, IHttpClientFactory? http = null) : IToolKind
{
    const string ClientId = "clientId";
    public static TimeSpan Margin = TimeSpan.FromMinutes(5);
    readonly HttpClient? _own = http is null ? new HttpClient() : null;
    HttpClient Http => _own ?? http!.CreateClient("mcp-kind");
    readonly ConcurrentDictionary<long, ShortLivedCredential> _tokens = new();
    readonly ConcurrentDictionary<long, SemaphoreSlim> _refreshing = new();

    public string Id => options.Id;
    public string Name => options.Name;
    public string Group => "tool";
    public string Description => options.Description;
    public string? GitHost => null;
    public (string One, string Many) ResourceNoun => tool.ResourceNoun;
    public string SetupNote => tool.SetupNote;
    public string Summary(ConnectionRow connection) => tool.Summary(connection);
    public Uri McpUrl => new(options.McpUrl);

    public IReadOnlyList<KindField> SetupFields { get; } =
    [
        new(ClientId, "Client ID", "On the OAuth application's page"),
        new("clientSecret", "Client secret", "On the same page; kept encrypted on this server", Secret: true),
    ];

    public string? CheckSetup(IReadOnlyDictionary<string, string> settings, string? secret)
    {
        if (!settings.TryGetValue(ClientId, out var id) || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_.-]{4,200}$"))
            return "Add the OAuth application's client ID, from its page.";
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 8) return "Add the OAuth application's client secret, from its page.";
        return null;
    }

    public string ConnectUrl(KindSetup setup, string state, string callback)
    {
        var q = new Dictionary<string, string>
        {
            ["client_id"] = setup.Settings[ClientId], ["redirect_uri"] = callback, ["response_type"] = "code", ["scope"] = options.Scopes, ["state"] = state,
        };
        foreach (var (k, v) in options.AuthorizeExtras) q[k] = v;
        return options.AuthorizeUrl + "?" + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
    }

    public async Task<ConnectedAccount> CompleteAsync(KindSetup setup, IReadOnlyDictionary<string, string> callback, CancellationToken ct)
    {
        if (callback.GetValueOrDefault("error") is { Length: > 0 } error)
            throw new ConnectionException(error == "access_denied" ? $"{Name} wasn't connected: the install was cancelled." : $"{Name} said {error}.");
        if (callback.GetValueOrDefault("code") is not { Length: > 0 } code) throw new ConnectionException($"{Name} didn't send back a code.");
        JsonNode res;
        try { res = await Token(setup, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = callback.GetValueOrDefault("redirect_uri") ?? "" }, ct); }
        catch (UnauthorizedAccessException e) { throw new ConnectionException($"{Name} said 400: {e.Message}"); }
        var refresh = (string?)res["refresh_token"] ?? throw new ConnectionException($"{Name} gave no refresh token, so CoWork couldn't stay connected.");
        var access = (string?)res["access_token"] ?? throw new ConnectionException($"{Name} gave no token.");
        var (account, externalId) = await tool.AccountAsync(Http, access, ct);
        return new ConnectedAccount(account, externalId, refresh);
    }

    public async Task<IReadOnlyList<Resource>> ReachAsync(KindSetup setup, ConnectionRow connection, CancellationToken ct)
    {
        try { return await tool.ReachAsync(Http, (await TokenAsync(setup, connection, false, ct)).Password, ct); }
        catch (UnauthorizedAccessException) { return await tool.ReachAsync(Http, (await TokenAsync(setup, connection, true, ct)).Password, ct); }
    }

    /// <summary>A tool's token reaches the whole workspace; the tool gateway narrows each call to the task's access.</summary>
    public Task<ShortLivedCredential> MintAsync(KindSetup setup, ConnectionRow connection, string resource, AccessLevel level, CancellationToken ct) =>
        TokenAsync(setup, connection, false, ct);

    public Uri GitUpstream(string resource) => throw new NotSupportedException($"{Name} isn't a git host.");

    public async Task<ShortLivedCredential> TokenAsync(KindSetup setup, ConnectionRow connection, bool renew, CancellationToken ct)
    {
        if (!renew && _tokens.TryGetValue(connection.Id, out var hit) && hit.ExpiresAt - DateTimeOffset.UtcNow > Margin) return hit;
        // one refresh at a time per connection: the tool replaces the refresh token each time, so two at once would lose one
        var gate = _refreshing.GetOrAdd(connection.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (!renew && _tokens.TryGetValue(connection.Id, out hit) && hit.ExpiresAt - DateTimeOffset.UtcNow > Margin) return hit;     // refreshed while this one waited
            var refresh = secrets.Read(connection.Id)
                ?? throw new ConnectionException($"CoWork has no token for {connection.Account}'s {Name} it can read. An admin connects it again in Connections.");
            JsonNode res;
            try { res = await Token(setup, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, ct); }
            catch (UnauthorizedAccessException) { throw new ConnectionException($"{Name} no longer accepts CoWork's token for {connection.Account}. An admin connects it again in Connections."); }
            var access = (string?)res["access_token"] ?? throw new ConnectionException($"{Name} gave no token.");
            if ((string?)res["refresh_token"] is { Length: > 0 } next && next != refresh) secrets.Save(connection.Id, next);
            var lifetime = (long?)res["expires_in"] is { } s and > 0 ? TimeSpan.FromSeconds(s) : TimeSpan.FromHours(1);
            var token = new ShortLivedCredential("", access, DateTimeOffset.UtcNow + lifetime);
            _tokens[connection.Id] = token;
            return token;
        }
        finally { gate.Release(); }
    }

    /// <summary>The token endpoint, with the application's client id and secret.</summary>
    async Task<JsonNode> Token(KindSetup setup, Dictionary<string, string> form, CancellationToken ct)
    {
        if (setup.Secret is null) throw new ConnectionException($"The {Name} application's client secret can't be read on this server. An admin sets {Name} up again in Connections.");
        form["client_id"] = setup.Settings[ClientId]; form["client_secret"] = setup.Secret;
        HttpResponseMessage res;
        try { res = await Http.PostAsync(options.TokenUrl, new FormUrlEncodedContent(form), ct); }
        catch (HttpRequestException e) { throw new ConnectionException($"{Name} couldn't be reached ({e.Message})."); }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            JsonNode? body = null;
            try { body = JsonNode.Parse(text); } catch (JsonException) { }
            if (res.IsSuccessStatusCode && body is not null) return body;
            var said = (string?)body?["error_description"] ?? (string?)body?["error"];
            if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized && (string?)body?["error"] is "invalid_grant") throw new UnauthorizedAccessException(said);
            throw new ConnectionException($"{Name} said {(int)res.StatusCode}{(said is null ? "" : $": {said}")}.");
        }
    }

    /// <summary>A refused token: the next call gets a new one.</summary>
    public void Forget(long connectionId) => _tokens.TryRemove(connectionId, out _);

    public ToolCallScope Scope(ToolCall call) => tool.Scope(call);
    public Resource? Resolve(string named, IReadOnlyList<Resource> reach) => tool.Resolve(named, reach);
    public JsonObject Attribute(ToolCall call, string line) => tool.Attribute(call, line);
    public string Describe(ToolCall call) => tool.Describe(call);
    public string? Text(ToolCall call) => tool.Text(call);
    public string Done(ToolCall call) => tool.Done(call);
    public FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead) => tool.Filter(text, reach, mayRead);
}
