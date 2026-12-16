using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// A package kind over MCP (Connections; ideas/connection-packages): one kind for every connection package with a hosted MCP server, everything
/// about its service from the package's connection.json (<see cref="ConnectionPackage"/>, its rules in <see cref="PackageRules"/>). An admin
/// sets it up once with the company's OAuth application for the service (its client id, and its client secret, encrypted); connecting sends the
/// admin to the package's authorize page, where the application is installed in the company's account and acts as itself (with the package's
/// extras: Linear's <c>actor=app</c>), never as the person who connected it. The service hands back a refresh token, which is the connection's
/// own secret (<see cref="ConnectionSecrets"/>); each access token comes from it, and the service may replace the refresh token each time it is
/// used. Which account it is and what it reaches come through the service's own MCP tools, as the package says (Linear: get_workspace,
/// list_teams).
/// </summary>
public sealed class PackageKind(ConnectionPackage package, ConnectionSecrets secrets, IHttpClientFactory? http = null) : IPackageKind, IOutsideDocuments
{
    /// <summary>The most pages of resources a list is read to.</summary>
    public const int MostPages = 20;
    const string ClientId = "clientId";
    public static TimeSpan Margin = TimeSpan.FromMinutes(5);
    readonly HttpClient? _own = http is null ? new HttpClient() : null;
    HttpClient Http => _own ?? http!.CreateClient("mcp-kind");
    readonly ConcurrentDictionary<long, ShortLivedCredential> _tokens = new();
    readonly ConcurrentDictionary<long, SemaphoreSlim> _refreshing = new();

    readonly PackageRules _rules = new(package);
    readonly PackageOAuth _oauth = package.OAuth ?? throw new ArgumentException($"{package.Id} has its own connection service: it is a ServiceKind.");
    readonly PackageAccountRule _account = package.Account!;
    readonly PackageListRule _list = package.Resource.List!;

    public ConnectionPackage Package => package;
    public string Id => package.Id;
    public string Name => package.Title;
    public string Group => "tool";
    public string Description => package.Says;
    public string? GitHost => null;
    public (string One, string Many) ResourceNoun => (package.Resource.One, package.Resource.Many);
    public string SetupNote => package.SetupNote;
    public string Summary(ConnectionRow connection) => package.Connected.Replace("{account}", connection.Account);
    public IReadOnlyList<PackageMcpServer> McpServers => package.Mcp;

    /// <summary>Where a tool the package names is: "server/tool" (drive/list_shared_drives), or a plain name on its first server.</summary>
    (Uri Url, string Tool) Target(string reference)
    {
        var slash = reference.IndexOf('/');
        var server = slash > 0 ? package.Mcp.First(s => s.Name == reference[..slash]) : package.Mcp[0];
        return (new Uri(server.Url), slash > 0 ? reference[(slash + 1)..] : reference);
    }
    /// <summary>How an agent names something in a resource, for the gateway's instructions: "an issue like LUM-142".</summary>
    public string? Example => package.Resource.Example;
    public string? AccountWide => package.Resource.AccountWide;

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
            ["client_id"] = setup.Settings[ClientId], ["redirect_uri"] = callback, ["response_type"] = "code", ["scope"] = _oauth.Scopes, ["state"] = state,
        };
        foreach (var (k, v) in _oauth.Extras) q[k] = v;
        return _oauth.Authorize + "?" + string.Join("&", q.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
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
        var (account, externalId) = _account.FromIdToken ? AccountOfIdToken(res) : await AccountAsync(access, ct);
        return new ConnectedAccount(account, externalId, refresh);
    }

    /// <summary>The account from the sign-in itself, for a service with no tool that says whom CoWork acts as (Google's): the OpenID Connect ID
    /// token the token endpoint gave with the access token, over its own TLS connection, so its claims are the endpoint's word.</summary>
    (string Account, string ExternalId) AccountOfIdToken(JsonNode tokenResponse)
    {
        var parts = ((string?)tokenResponse["id_token"] ?? "").Split('.');
        if (parts.Length < 2) throw new ConnectionException($"{Name} didn't say which account signed in: its package asks for \"openid\" in its scopes.");
        JsonNode? claims;
        try
        {
            var b64 = parts[1].Replace('-', '+').Replace('_', '/');
            claims = JsonNode.Parse(Convert.FromBase64String(b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=')));
        }
        catch (Exception e) when (e is FormatException or JsonException) { throw new ConnectionException($"{Name} sent a sign-in CoWork can't read."); }
        var id = PackageRules.StringAt(claims, _account.Id) is { Length: > 0 } i ? i : throw new ConnectionException($"{Name} didn't say which account signed in.");
        return (PackageRules.StringAt(claims, _account.Name) is { Length: > 0 } n ? n : id, id);
    }

    /// <summary>The account <paramref name="token"/> acts in, from the package's account tool: its name and the service's id for it.</summary>
    async Task<(string Account, string ExternalId)> AccountAsync(string token, CancellationToken ct)
    {
        var rule = _account;
        JsonNode? answer;
        var (url, tool) = Target(rule.Tool);
        try { answer = await McpClient.CallToolAsync(Http, url, Name, token, tool, new JsonObject(), ct); }
        catch (UnauthorizedAccessException) { throw new ConnectionException($"{Name} refused the token it just gave."); }
        var id = PackageRules.StringAt(answer, rule.Id) is { Length: > 0 } i ? i : throw new ConnectionException($"{Name} didn't say which account CoWork's app is in.");
        return (PackageRules.StringAt(answer, rule.Name) is { Length: > 0 } n ? n : Name, id);
    }

    public async Task<IReadOnlyList<Resource>> ReachAsync(KindSetup setup, ConnectionRow connection, CancellationToken ct)
    {
        try { return await ListAsync((await TokenAsync(setup, connection, false, ct)).Password, ct); }
        catch (UnauthorizedAccessException) { return await ListAsync((await TokenAsync(setup, connection, true, ct)).Password, ct); }
    }

    /// <summary>What <paramref name="token"/> reaches, from the package's list tool, page by page: each resource's id, name and key.</summary>
    async Task<IReadOnlyList<Resource>> ListAsync(string token, CancellationToken ct)
    {
        var rule = _list;
        var found = new List<Resource>();
        var args = (JsonObject)rule.Arguments.DeepClone();
        for (var page = 0; page < MostPages; page++)
        {
            var (url, tool) = Target(rule.Tool);
            var answer = await McpClient.CallToolAsync(Http, url, Name, token, tool, args, ct);
            foreach (var item in PackageRules.At(answer, rule.Items) as JsonArray ?? [])
                if (PackageRules.StringAt(item, rule.Id) is { Length: > 0 } id)
                    found.Add(new Resource(id, PackageRules.StringAt(item, rule.Name) ?? id, null, false, PackageRules.StringAt(item, rule.Key)));
            if (rule.Next is null || PackageRules.StringAt(answer, rule.Next) is not { Length: > 0 } next) break;
            args[rule.Cursor!] = next;
        }
        return found.DistinctBy(r => r.Id).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>A tool's token reaches the whole workspace; the tool gateway narrows each call to the task's access.</summary>
    public Task<ShortLivedCredential> MintAsync(KindSetup setup, ConnectionRow connection, string resource, AccessLevel level, CancellationToken ct) =>
        TokenAsync(setup, connection, false, ct);

    public Uri GitUpstream(string resource) => throw new NotSupportedException($"{Name} isn't a git host.");

    // ---- documents its connection.json declares (writing together): read by their id, saved back, a note naming who edited ----

    public IReadOnlyList<OutsideDocumentKind> DocumentKinds =>
        (package.Documents ?? new Dictionary<string, PackageDocumentRule>()).Values.Select(d => new OutsideDocumentKind(d.Kind, d.Noun, d.Example, d.Write is not null)).ToList();

    PackageDocumentRule Rule(string kind) => package.Documents?.GetValueOrDefault(kind) ?? throw new ConnectionException($"{Name} has no {kind}s that open as documents.");

    public string? ResourceNamed(string kind, string id)
    {
        if (package.Documents?.GetValueOrDefault(kind) is not { } d) return null;
        if (d.Pattern is null) return Resource.AccountWideId;
        var m = d.Pattern.Match(id);
        return !m.Success ? null : m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1].Value : Resource.AccountWideId;
    }

    async Task<JsonNode?> CallAs(KindSetup setup, ConnectionRow connection, PackageCall call, JsonObject args, CancellationToken ct)
    {
        var (url, tool) = Target(call.Tool);
        try { return await McpClient.CallToolAsync(Http, url, Name, (await TokenAsync(setup, connection, false, ct)).Password, tool, args, ct); }
        catch (UnauthorizedAccessException) { return await McpClient.CallToolAsync(Http, url, Name, (await TokenAsync(setup, connection, true, ct)).Password, tool, args, ct); }
    }

    public async Task<OutsideDocument?> ReadDocumentAsync(KindSetup setup, ConnectionRow connection, string kind, string id, CancellationToken ct)
    {
        var d = Rule(kind);
        JsonNode? answer;
        try { answer = await CallAs(setup, connection, d.Read, d.Read.With(id), ct); }
        catch (ConnectionException e) when (e.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)) { return null; }
        if (answer is null) return null;
        var text = PackageRules.StringAt(answer, d.Text) ?? "";
        var revision = (d.Revision is null ? null : PackageRules.StringAt(answer, d.Revision))
            ?? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..16];
        var fields = d.Fields.Select(f => (f.Label, Value: PackageRules.StringAt(answer, f.Pointer))).Where(f => !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => new OutsideField(f.Label, f.Value!)).ToList();
        return new OutsideDocument(PackageRules.StringAt(answer, d.Title) ?? id, text, revision, d.Url is null ? null : PackageRules.StringAt(answer, d.Url), fields);
    }

    public async Task<string> SaveDocumentAsync(KindSetup setup, ConnectionRow connection, string kind, string id, string text, CancellationToken ct)
    {
        var d = Rule(kind);
        if (d.Write is null) throw new ConnectionException($"A {Name} {d.Noun} is read only here.");
        await CallAs(setup, connection, d.Write, d.Write.With(id, text), ct);
        return (await ReadDocumentAsync(setup, connection, kind, id, ct))?.Revision ?? "";
    }

    public async Task NoteAsync(KindSetup setup, ConnectionRow connection, string kind, string id, string text, CancellationToken ct)
    {
        if (Rule(kind).Note is { } note) await CallAs(setup, connection, note, note.With(id, text), ct);
    }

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
        try { res = await Http.PostAsync(_oauth.Token, new FormUrlEncodedContent(form), ct); }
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

    public ToolCallScope Scope(ToolCall call) => _rules.Scope(call);
    public Resource? Resolve(string named, IReadOnlyList<Resource> reach) => _rules.Resolve(named, reach);
    public JsonObject Attribute(ToolCall call, string line) => _rules.Attribute(call, line);
    public string Describe(ToolCall call) => _rules.Describe(call);
    public string? Text(ToolCall call) => _rules.Text(call);
    public string Done(ToolCall call) => _rules.Done(call);
    public FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead) => _rules.Filter(text, reach, mayRead);
}
