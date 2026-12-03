using System.Net;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Who manages a channel: an admin or whoever made it may rename or delete it; nobody else may.</summary>
public class ChannelManagementTests
{
    /// <summary>Lumen Labs with Alex (admin) and Rosa; Alex made #checkout-app.</summary>
    static async Task<(TestApp App, Person Alex, Person Rosa, long CheckoutApp)> AChannelAlexMade()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return (app, alex, rosa, await alex.Channel("checkout-app"));
    }

    [Fact]
    public async Task DeleteChannel_BySomeoneWhoIsNeitherAdminNorItsMaker_IsForbidden()
    {
        var (app, _, rosa, checkoutApp) = await AChannelAlexMade();
        using var _app = app;

        var r = await rosa.Http.DeleteAsync($"/api/channels/{checkoutApp}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task RenameChannel_BySomeoneWhoIsNeitherAdminNorItsMaker_IsForbidden()
    {
        var (app, _, rosa, checkoutApp) = await AChannelAlexMade();
        using var _app = app;

        var r = await rosa.Http.PatchAsJsonAsync($"/api/channels/{checkoutApp}", new { name = "x" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task DeleteChannel_ByItsMaker_IsAccepted()
    {
        var (app, _, rosa, _) = await AChannelAlexMade();
        using var _app = app;
        var rosas = await rosa.Channel("rosas");

        var r = await rosa.Http.DeleteAsync($"/api/channels/{rosas}");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
