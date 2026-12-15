using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>Server settings › Services as someone who isn't an admin sees it: the services that may post in channels they can see, read only,
/// without Recent sign-ins (a refusal names repositories and refs).</summary>
public class ServicesSeenByEveryoneTests
{
    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_ListTheOnesPostingWhereTheyCanSee()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var services = (await w.AsSeenBy(w.Rosa)).GetProperty("services").EnumerateArray().Select(s => s.GetProperty("name").GetString());

        Assert.Equal(["checkout-app CI"], services);
    }

    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_CantBeManaged()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var page = await w.AsSeenBy(w.Rosa);

        Assert.False(page.GetProperty("canManage").GetBoolean());
    }

    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_HaveNoRecentSignIns()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        await w.Post(w.PullRequestToken(), "deploys", "Deployed checkout-app 51c0aa9 to staging");

        var service = (await w.AsSeenBy(w.Rosa)).GetProperty("services").EnumerateArray().Single();

        Assert.Equal(JsonValueKind.Null, service.GetProperty("recent").ValueKind);
    }

    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_LeaveOutOnePostingOnlyInAPrivateChannelTheyCantSee()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var releases = await w.Alex.Channel("releases", priv: true);
        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, releases))).EnsureSuccessStatusCode();

        var services = (await w.AsSeenBy(w.Rosa)).GetProperty("services").EnumerateArray();

        Assert.Empty(services);
    }

    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_NameOnlyTheChannelsTheyCanSee()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var releases = await w.Alex.Channel("releases", priv: true);
        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.Deploys, releases))).EnsureSuccessStatusCode();

        var service = (await w.AsSeenBy(w.Rosa)).GetProperty("services").EnumerateArray().Single();

        Assert.Equal(["deploys"], service.GetProperty("channels").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task ChangeService_BySomeoneWhoIsntAnAdmin_IsForbidden()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Rosa.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.CheckoutApp));

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
