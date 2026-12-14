using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>Where the GitHub kind finds GitHub: its REST API and its web address (the app's install page, and git smart HTTP). Configuration
/// (COWORK_GITHUB__APIURL, COWORK_GITHUB__WEBURL) points them at GitHub Enterprise, or at the stand-in the live checks use.</summary>
public sealed record GitHubOptions(string ApiUrl, string WebUrl)
{
    public static GitHubOptions From(IConfiguration cfg) => new(
        (cfg["COWORK_GITHUB:APIURL"] ?? "https://api.github.com").TrimEnd('/'),
        (cfg["COWORK_GITHUB:WEBURL"] ?? "https://github.com").TrimEnd('/'));
}

/// <summary>
/// The git host kind for GitHub: the company's GitHub is CoWork's GitHub App, which an admin made for the company and installed on its
/// organisation (docs/connections-github.md). An admin sets the kind up once with the app's id, its name and its private key (encrypted under
/// the server's key ring); each installation is a connection. The app acts as itself, as CoWork. Everything GitHub-specific is in this file.
/// <list type="bullet">
/// <item>Connect: the app's install page (<c>/apps/{name}/installations/new?state=</c>); GitHub sends the admin to the app's Setup URL, the
/// server's connect callback, with <c>installation_id</c>.</item>
/// <item>Reach: the installation's repositories (<c>GET /installation/repositories</c>), with a token for the installation.</item>
/// <item>Mint: an installation access token narrowed to one repository and <c>contents: read|write</c>, which GitHub makes valid for an hour.</item>
/// </list>
/// </summary>
public sealed class GitHubConnections(GitHubOptions options, IHttpClientFactory? http = null) : IConnectionKind
{
    const string AppId = "appId", AppName = "appName";
    // a client from the factory per request, as the factory means it to be used: one kept in this singleton would hold the factory's handler,
    // and with it the server's services, for the handler's lifetime, and would never see DNS changes
    readonly HttpClient? _own = http is null ? new HttpClient() : null;
    HttpClient Http => _own ?? http!.CreateClient("github");

    public string Id => "github";
    public string Name => "GitHub";
    public string Group => "repository-host";
    public string Description => "Install CoWork's app on your organisation";
    public string? GitHost => "github.com";
    public (string One, string Many) ResourceNoun => ("repository", "repositories");
    public string SetupNote => "Make the app on GitHub first: its permissions are Contents (read and write) and Metadata (read), and its Setup URL is {callback}. " +
        "Then enter its details here. The private key is kept encrypted on this server.";
    public string Summary(ConnectionRow connection) => $"CoWork's app on the {connection.Account} organisation";

    public IReadOnlyList<KindField> SetupFields { get; } =
    [
        new(AppId, "App ID", "On the app's page in GitHub, under About"),
        new(AppName, "App name", "As in its address: github.com/apps/<name>"),
        new("privateKey", "Private key", "The .pem file GitHub made for the app", Secret: true, Multiline: true),
    ];

    public string? CheckSetup(IReadOnlyDictionary<string, string> settings, string? secret)
    {
        if (!settings.TryGetValue(AppId, out var id) || !long.TryParse(id, out _)) return "Add the app's ID, a number from its page in GitHub.";
        if (!settings.TryGetValue(AppName, out var name) || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9][a-z0-9-]{0,99}$"))
            return "Add the app's name as it is in its address, github.com/apps/<name>.";
        if (string.IsNullOrWhiteSpace(secret)) return "Add the app's private key, the .pem file GitHub made for it.";
        try { using var rsa = RSA.Create(); rsa.ImportFromPem(secret); }
        catch (Exception) { return "That isn't a private key: paste the whole .pem file, from -----BEGIN to -----END."; }
        return null;
    }

    public string ConnectUrl(KindSetup setup, string state, string callback) =>
        $"{options.WebUrl}/apps/{Uri.EscapeDataString(setup.Settings[AppName])}/installations/new?state={Uri.EscapeDataString(state)}";

    public async Task<ConnectedAccount> CompleteAsync(KindSetup setup, IReadOnlyDictionary<string, string> callback, CancellationToken ct)
    {
        if (callback.GetValueOrDefault("setup_action") == "request")
            throw new ConnectionException("GitHub asked an owner of the organisation to approve the app. Connect it again once they have.");
        if (!long.TryParse(callback.GetValueOrDefault("installation_id"), out var installation))
            throw new ConnectionException("GitHub didn't say which installation it made.");
        var found = await Send(HttpMethod.Get, $"/app/installations/{installation}", AppToken(setup), null, ct);
        var account = (string?)found["account"]?["login"] ?? throw new ConnectionException("GitHub didn't say which account the app is on.");
        return new ConnectedAccount(account, installation.ToString());
    }

    public async Task<IReadOnlyList<Resource>> ReachAsync(KindSetup setup, ConnectionRow connection, CancellationToken ct)
    {
        var token = await InstallationToken(setup, connection, null, ct);
        var list = new List<Resource>();
        for (var page = 1; page <= 10; page++)
        {
            var res = await Send(HttpMethod.Get, $"/installation/repositories?per_page=100&page={page}", token.Token, null, ct);
            var repos = res["repositories"] as JsonArray ?? new JsonArray();
            foreach (var r in repos)
                if ((string?)r?["full_name"] is { } full)
                    list.Add(new Resource(full, (string?)r!["name"] ?? full, (string?)r["default_branch"], (bool?)r["private"] ?? false));
            if (repos.Count < 100) break;
        }
        return list.OrderBy(r => r.Id, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<ShortLivedCredential> MintAsync(KindSetup setup, ConnectionRow connection, string resource, AccessLevel level, CancellationToken ct)
    {
        var slash = resource.IndexOf('/');
        if (slash <= 0 || !string.Equals(resource[..slash], connection.Account, StringComparison.OrdinalIgnoreCase))
            throw new ConnectionException($"{resource} isn't in {connection.Account}'s GitHub.");
        var token = await InstallationToken(setup, connection, (resource[(slash + 1)..], level), ct);
        return new ShortLivedCredential("x-access-token", token.Token, token.ExpiresAt);
    }

    public Uri GitUpstream(string resource) => new($"{options.WebUrl}/{resource}.git");

    /// <summary>An installation access token: for the whole installation (to list what it reaches), or narrowed to one repository and level.</summary>
    async Task<(string Token, DateTimeOffset ExpiresAt)> InstallationToken(KindSetup setup, ConnectionRow connection, (string Repository, AccessLevel Level)? narrow, CancellationToken ct)
    {
        var body = narrow is { } n
            ? new JsonObject { ["repositories"] = new JsonArray(n.Repository), ["permissions"] = new JsonObject { ["contents"] = n.Level == AccessLevel.Write ? "write" : "read" } }
            : new JsonObject { ["permissions"] = new JsonObject { ["metadata"] = "read" } };
        var res = await Send(HttpMethod.Post, $"/app/installations/{connection.ExternalId}/access_tokens", AppToken(setup), body, ct);
        var token = (string?)res["token"] ?? throw new ConnectionException("GitHub gave no token.");
        var expires = DateTimeOffset.TryParse((string?)res["expires_at"], out var at) ? at : DateTimeOffset.UtcNow.AddMinutes(55);
        return (token, expires);
    }

    /// <summary>A JSON Web Token that proves the call comes from the app: RS256 with its private key, for nine minutes (GitHub takes ten at most).</summary>
    static string AppToken(KindSetup setup)
    {
        if (setup.Secret is null) throw new ConnectionException("The GitHub app's private key can't be read on this server. An admin sets GitHub up again in Connections.");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var head = B64(JsonSerializer.SerializeToUtf8Bytes(new { alg = "RS256", typ = "JWT" }));
        var claims = B64(JsonSerializer.SerializeToUtf8Bytes(new { iat = now - 60, exp = now + 540, iss = setup.Settings[AppId] }));
        using var rsa = RSA.Create();
        rsa.ImportFromPem(setup.Secret);
        var sig = rsa.SignData(Encoding.ASCII.GetBytes($"{head}.{claims}"), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{head}.{claims}.{B64(sig)}";
    }

    async Task<JsonNode> Send(HttpMethod method, string path, string bearer, JsonObject? body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, options.ApiUrl + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        req.Headers.TryAddWithoutValidation("User-Agent", "cowork-connections/0.1");
        if (body is not null) req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        HttpResponseMessage res;
        try { res = await Http.SendAsync(req, ct); }
        catch (HttpRequestException e) { throw new ConnectionException($"GitHub couldn't be reached ({e.Message})."); }
        using (res)
        {
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                string? said = null;
                try { said = (string?)JsonNode.Parse(text)?["message"]; } catch (JsonException) { }
                throw new ConnectionException($"GitHub said {(int)res.StatusCode}{(said is null ? "" : $": {said}")}.");
            }
            return JsonNode.Parse(text) ?? new JsonObject();
        }
    }
}
