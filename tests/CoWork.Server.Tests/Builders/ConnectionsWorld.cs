using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Lumen Labs with a pretend GitHub (<see cref="FakeGitHub"/>): Alex is the admin, Rosa isn't. Steps for setting GitHub up and
/// connecting the company's organisation, as an admin's browser does them.</summary>
public sealed record ConnectionsWorld(TestApp App, FakeGitHub GitHub, Person Alex, Person Rosa) : IAsyncDisposable
{
    public static async Task<ConnectionsWorld> LumenLabs()
    {
        var gh = await FakeGitHub.Start();
        var app = new TestApp(settings: gh.Settings);
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new ConnectionsWorld(app, gh, alex, rosa);
    }

    /// <summary><paramref name="who"/> sets the GitHub kind up with the app's id, name and private key (by default, the pretend app's).</summary>
    public Task<HttpResponseMessage> SetUpGitHub(Person? who = null, string? privateKey = null) =>
        (who ?? Alex).Http.PutAsJsonAsync("/api/connections/kinds/github", new
        {
            settings = new Dictionary<string, string> { ["appId"] = FakeGitHub.AppId, ["appName"] = FakeGitHub.AppName },
            secret = privateKey ?? GitHub.PrivateKeyPem,
        });

    /// <summary><paramref name="who"/> presses Connect for GitHub: where the server sends their browser.</summary>
    public async Task<Uri> Authorize(Person? who = null)
    {
        var r = await (who ?? Alex).Http.GetAsync("/api/connections/github/authorize");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return r.Headers.Location!;
    }

    /// <summary>GitHub's install page, done: it sends <paramref name="who"/>'s browser to the app's Setup URL with the installation and the state.
    /// Returns where CoWork then sends the browser.</summary>
    public async Task<string> BackFromGitHub(Uri installPage, Person? who = null, long installation = FakeGitHub.Installation, string? state = null)
    {
        state ??= System.Web.HttpUtility.ParseQueryString(installPage.Query)["state"];
        var r = await (who ?? Alex).Http.GetAsync($"/api/connections/callback?installation_id={installation}&setup_action=install&state={Uri.EscapeDataString(state ?? "")}");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return r.Headers.Location!.OriginalString;
    }

    /// <summary>Alex sets GitHub up and connects lumen-labs: the company's GitHub.</summary>
    public Task<long> LumenLabsOnGitHub() => LumenLabsOnGitHub(App, GitHub, Alex);

    /// <summary>On any server pointed at <paramref name="gitHub"/>: <paramref name="admin"/> sets GitHub up and connects lumen-labs.</summary>
    public static async Task<long> LumenLabsOnGitHub(TestApp app, FakeGitHub gitHub, Person admin)
    {
        var w = new ConnectionsWorld(app, gitHub, admin, admin);
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();
        await w.BackFromGitHub(await w.Authorize());
        return app.Sql().ExecuteScalar<long>("SELECT id FROM connections WHERE removed_at IS NULL");
    }

    /// <summary>The Connections dialog as Alex sees it.</summary>
    public async Task<JsonElement> Dialog() => await Alex.Http.GetFromJsonAsync<JsonElement>("/api/connections");

    public async ValueTask DisposeAsync() { App.Dispose(); await GitHub.DisposeAsync(); }
}
