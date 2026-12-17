using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>Whose account a kind that reads a sign-in on the server's machine is signed in as: whether there is one, the login, and the plan
/// ("Copilot Business") when the vendor says. Never the token.</summary>
public sealed record MachineSignIn(bool SignedIn, string? Login, string? Plan)
{
    public static readonly MachineSignIn None = new(false, null, null);
}

/// <summary>
/// The GitHub Copilot sign-in OpenCode keeps on the server's own machine (decided 17 December 2026, "Your Copilot plan, on this machine"): read
/// only, from <c>COWORK_COPILOT_AUTH</c>, else OpenCode's data folder of the user the server runs as. GitHub says, for that sign-in, where Copilot's
/// API is (an individual, business or enterprise plan each have their own), whose login it is and which plan; that answer is kept an hour.
/// <c>COWORK_COPILOT_GITHUB_API</c> moves GitHub's API elsewhere (tests and live checks use a stand-in).
/// </summary>
public sealed class CopilotSignIn(HttpClient http, ILogger log, string? authPath = null, string? gitHubApi = null)
{
    /// <summary>Copilot's API when GitHub doesn't say.</summary>
    public const string DefaultCopilotApi = "https://api.githubcopilot.com";
    readonly string _gitHubApi = (string.IsNullOrWhiteSpace(gitHubApi) ? "https://api.github.com" : gitHubApi).TrimEnd('/');
    (string TokenHash, CopilotUser User, DateTime Until)? _user;

    /// <summary>What GitHub says about a sign-in: Copilot's API address, and whose plan it is when it says.</summary>
    public sealed record CopilotUser(string Api, string? Login, string? Plan);

    /// <summary>Where the sign-in is read from.</summary>
    public string AuthPath { get; } = !string.IsNullOrEmpty(authPath) ? authPath : DefaultAuthPath();

    static string DefaultAuthPath()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var data = string.IsNullOrEmpty(xdg) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share") : xdg;
        return Path.Combine(data, "opencode", "auth.json");
    }

    /// <summary>The GitHub token of the sign-in, or null when this machine isn't signed in. It stays in the server.</summary>
    public string? GitHubToken()
    {
        try
        {
            if (!File.Exists(AuthPath)) return null;
            var node = JsonNode.Parse(File.ReadAllText(AuthPath))?["github-copilot"];
            return (string?)node?["refresh"] is { Length: > 0 } r ? r : (string?)node?["access"] is { Length: > 0 } a ? a : null;
        }
        catch { return null; }
    }

    /// <summary>Whose the sign-in is, as GitHub says it.</summary>
    public async Task<MachineSignIn> Whose(CancellationToken ct)
    {
        if (GitHubToken() is not { } gh) return MachineSignIn.None;
        var user = await User(gh, ct);
        return new MachineSignIn(true, user.Login, user.Plan);
    }

    /// <summary>What GitHub says about <paramref name="gh"/> (<c>copilot_internal/user</c>, then <c>/user</c> for the login if it gave none), asked
    /// once an hour (a minute when GitHub didn't answer). When GitHub can't be asked, Copilot's usual API address and no login.</summary>
    public async Task<CopilotUser> User(string gh, CancellationToken ct)
    {
        var hash = Tokens.Hash(gh);
        if (_user is { } cached && cached.TokenHash == hash && DateTime.UtcNow < cached.Until) return cached.User;
        string api = DefaultCopilotApi; string? login = null, plan = null;
        var known = false;
        try
        {
            if (await Get(gh, "/copilot_internal/user", ct) is { } me)
            {
                known = true;
                if ((string?)me["endpoints"]?["api"] is { Length: > 0 } a) api = a.TrimEnd('/');
                login = (string?)me["login"] is { Length: > 0 } l ? l : null;
                plan = PlanLabel((string?)me["copilot_plan"], (string?)me["access_type_sku"]);
            }
            if (login is null && await Get(gh, "/user", ct) is { } user) { known = true; login = (string?)user["login"] is { Length: > 0 } l ? l : null; }
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        { log.LogWarning("couldn't ask GitHub about the Copilot sign-in ({Message}); using {Api}", e.Message, api); }
        var found = new CopilotUser(api, login, plan);
        _user = (hash, found, DateTime.UtcNow + (known ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(1)));   // GitHub away: asked again soon
        return found;
    }

    async Task<JsonNode?> Get(string gh, string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _gitHubApi + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", gh);
        req.Headers.TryAddWithoutValidation("User-Agent", "cowork-gateway/0.1");
        req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2025-04-01");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        try { return JsonNode.Parse(await res.Content.ReadAsStringAsync(ct)); } catch { return null; }
    }

    /// <summary>The plan as GitHub names it on its pricing page, from <c>copilot_plan</c> (and the seat's sku, which tells Pro from Pro+); null
    /// for a plan it doesn't know, so nothing wrong is said.</summary>
    public static string? PlanLabel(string? plan, string? sku) => plan switch
    {
        "free" => "Copilot Free",
        "individual" when sku?.Contains("plus", StringComparison.OrdinalIgnoreCase) == true => "Copilot Pro+",
        "individual" when sku?.Contains("free", StringComparison.OrdinalIgnoreCase) == true => "Copilot Free",
        "individual" => "Copilot Pro",
        "individual_pro" => "Copilot Pro+",
        "business" => "Copilot Business",
        "enterprise" => "Copilot Enterprise",
        _ => null,
    };
}
