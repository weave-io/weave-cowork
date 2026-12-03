using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>A server nobody set a sign-in provider up for says so and has no way in: there is no password to fall back on.</summary>
public class ServerWithoutSignInProviderTests
{
    [Fact]
    public async Task SetupStatus_WithoutASignInProvider_SaysThereIsNoSingleSignOn()
    {
        using var app = new TestApp(sso: false);

        var status = await app.CreateClient().GetFromJsonAsync<JsonElement>("/api/setup/status");

        Assert.False(status.GetProperty("sso").GetBoolean());
    }

    [Fact]
    public async Task SingleSignOn_WithoutASignInProvider_SendsTheBrowserHome()
    {
        using var app = new TestApp(sso: false);

        var r = await app.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/auth/sso?intent=setup");

        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/", r.Headers.Location!.OriginalString);
    }
}
