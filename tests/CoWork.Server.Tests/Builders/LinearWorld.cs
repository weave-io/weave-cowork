using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Lumen Labs with a pretend Linear (<see cref="FakeLinear"/>): Alex is the admin, Rosa isn't. Steps for setting Linear up with the
/// company's OAuth application and connecting the company's workspace, as an admin's browser does them.</summary>
public sealed record LinearWorld(TestApp App, FakeLinear Linear, Person Alex, Person Rosa) : IAsyncDisposable
{
    public static async Task<LinearWorld> LumenLabs()
    {
        var linear = await FakeLinear.Start();
        var app = new TestApp(settings: linear.Settings);
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new LinearWorld(app, linear, alex, rosa);
    }

    /// <summary><paramref name="who"/> sets the Linear kind up with the OAuth application's client id and secret (by default, the pretend one's).</summary>
    public Task<HttpResponseMessage> SetUpLinear(Person? who = null, string? clientSecret = null) => Put(who ?? Alex, clientSecret ?? FakeLinear.ClientSecretValue);

    static Task<HttpResponseMessage> Put(Person who, string clientSecret) =>
        who.Http.PutAsJsonAsync("/api/connections/kinds/linear", new { settings = new Dictionary<string, string> { ["clientId"] = FakeLinear.ClientIdValue }, secret = clientSecret });

    /// <summary><paramref name="who"/> presses Connect for Linear: where the server sends their browser.</summary>
    public async Task<Uri> Authorize(Person? who = null)
    {
        var r = await (who ?? Alex).Http.GetAsync("/api/connections/linear/authorize");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return r.Headers.Location!;
    }

    /// <summary>Linear's authorize page, done: it sends <paramref name="who"/>'s browser back with a code and the state. Returns where CoWork
    /// then sends the browser.</summary>
    public async Task<string> BackFromLinear(Uri authorizePage, Person? who = null, string code = FakeLinear.Code)
    {
        var state = System.Web.HttpUtility.ParseQueryString(authorizePage.Query)["state"];
        var r = await (who ?? Alex).Http.GetAsync($"/api/connections/callback?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state ?? "")}");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        return r.Headers.Location!.OriginalString;
    }

    /// <summary>Alex sets Linear up and connects the Lumen Labs workspace: the company's Linear.</summary>
    public Task<long> LumenLabsOnLinear() => LumenLabsOnLinear(App, Linear, Alex);

    /// <summary>On any server pointed at <paramref name="linear"/>: <paramref name="admin"/> sets Linear up and connects the Lumen Labs workspace.</summary>
    public static async Task<long> LumenLabsOnLinear(TestApp app, FakeLinear linear, Person admin)
    {
        var w = new LinearWorld(app, linear, admin, admin);
        (await w.SetUpLinear()).EnsureSuccessStatusCode();
        Assert.Equal("/?connected=Linear", await w.BackFromLinear(await w.Authorize()));
        return app.Sql().ExecuteScalar<long>("SELECT id FROM connections WHERE kind='linear' AND removed_at IS NULL");
    }

    /// <summary>The Connections dialog as Alex sees it.</summary>
    public async Task<JsonElement> Dialog() => await Alex.Http.GetFromJsonAsync<JsonElement>("/api/connections");

    /// <summary>The connection's refresh token as the server keeps it, decrypted.</summary>
    public string? KeptRefreshToken(long connection) => App.Services.GetService(typeof(ConnectionSecrets)) is ConnectionSecrets s ? s.Read(connection) : null;

    public async ValueTask DisposeAsync() { App.Dispose(); await Linear.DisposeAsync(); }
}
