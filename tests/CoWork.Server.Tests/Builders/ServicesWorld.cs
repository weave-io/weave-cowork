using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Lumen Labs with a service: Alex (admin) and Rosa, #deploys and #checkout-app, and the service checkout-app CI, which trusts tokens from
/// <see cref="FakeCiIssuer"/> for lumen/checkout-app's deploy.yml on refs/heads/main, with this server as the audience, and may post in #deploys.</summary>
public sealed record ServicesWorld(TestApp App, FakeCiIssuer Ci, Person Alex, Person Rosa, long Deploys, long CheckoutApp, long CheckoutAppCi) : IDisposable
{
    public const string Audience = "https://cowork.lumen.test";

    public static async Task<ServicesWorld> CheckoutAppCiPostingInDeploys(string preset = "any", string? issuer = null)
    {
        var ci = new FakeCiIssuer(issuer ?? FakeCiIssuer.Address);
        var app = new TestApp(services: s => s.AddHttpClient(ServiceTokens.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => ci));
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var deploys = await alex.Channel("deploys"); var checkoutApp = await alex.Channel("checkout-app");
        var r = await alex.Http.PostAsJsonAsync("/api/services", CheckoutAppCiAsEntered(preset, ci.Issuer, deploys));
        r.EnsureSuccessStatusCode();
        var id = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        return new ServicesWorld(app, ci, alex, rosa, deploys, checkoutApp, id);
    }

    /// <summary>What Alex enters under Server settings › Services for checkout-app CI.</summary>
    public static object CheckoutAppCiAsEntered(string preset, string issuer, params long[] channels) => new
    {
        name = "checkout-app CI", preset, issuer, audience = Audience,
        claims = new Dictionary<string, string> { ["repository"] = "lumen/checkout-app", ["ref"] = "refs/heads/main", ["workflow"] = "deploy.yml" },
        channelIds = channels,
    };

    /// <summary>The claims a deploy job's token has on main (the "any issuer" preset's claim names).</summary>
    public static Dictionary<string, object> DeployOnMain(string @ref = "refs/heads/main") => new()
    {
        ["sub"] = $"repo:lumen/checkout-app:ref:{@ref}", ["repository"] = "lumen/checkout-app", ["ref"] = @ref, ["workflow"] = "deploy.yml", ["run_id"] = "8813",
    };

    public string MainBranchToken() => Ci.TokenFor(DeployOnMain(), Audience);
    public string PullRequestToken() => Ci.TokenFor(DeployOnMain("refs/pull/88/merge"), Audience);

    /// <summary>What <c>cowork-post</c> does: the job's token as a bearer token, the channel and the text.</summary>
    public Task<HttpResponseMessage> Post(string? token, string channel, string body, string? clientId = null)
    {
        var http = App.CreateClient();
        if (token is not null) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http.PostAsJsonAsync("/api/services/posts", new { channel, body, clientId });
    }

    /// <summary>The services page as someone who isn't an admin sees it.</summary>
    public async Task<JsonElement> AsSeenBy(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/services");

    /// <summary>The service as Server settings › Services shows it to Alex.</summary>
    public async Task<JsonElement> AsAdminSeesIt() =>
        (await Alex.Http.GetFromJsonAsync<JsonElement>("/api/services")).GetProperty("services").EnumerateArray().Single(s => s.GetProperty("id").GetInt64() == CheckoutAppCi);

    public async Task<JsonElement> Bootstrap(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

    public void Dispose() => App.Dispose();
}
