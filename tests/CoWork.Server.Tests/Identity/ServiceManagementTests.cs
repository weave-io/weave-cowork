using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Identity;

/// <summary>Admins add, change and remove services under Server settings › Services; nobody else can.</summary>
public class ServiceManagementTests
{
    [Fact]
    public async Task AddService_ByAnAdmin_RecordsServiceAdded()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var added = Assert.Single(w.App.Events("ServiceAdded"));

        Assert.Equal(($"service-{w.CheckoutAppCi}", "checkout-app CI", FakeCiIssuer.Address), (added.StreamId, added.Str("name"), added.Str("issuer")));
    }

    [Fact]
    public async Task AddService_ByAnAdmin_ShowsWhatItTrustsAndWhereItMayPost()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var s = await w.AsAdminSeesIt();

        Assert.Equal(("refs/heads/main", "deploys"), (s.GetProperty("claims").GetProperty("ref").GetString(), s.GetProperty("channels").EnumerateArray().Single().GetString()));
    }

    [Fact]
    public async Task AddService_BySomeoneWhoIsntAnAdmin_IsForbidden()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Rosa.Http.PostAsJsonAsync("/api/services", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.CheckoutApp));

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Services_ForSomeoneWhoIsntAnAdmin_AreForbidden()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Rosa.Http.GetAsync("/api/services");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task AddService_WithNoClaimToMatch_IsRefusedSoNotEveryJobOfThatIssuerCanPost()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PostAsJsonAsync("/api/services", new
        {
            name = "Any job", preset = "any", issuer = FakeCiIssuer.Address, audience = ServicesWorld.Audience, claims = new Dictionary<string, string>(), channelIds = new[] { w.Deploys },
        });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Name at least one of", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AddService_WithAPlainHttpIssuerOnAnotherMachine_IsRefused()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PostAsJsonAsync("/api/services", ServicesWorld.CheckoutAppCiAsEntered("any", "http://ci.lumen.test", w.Deploys));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task AddService_WithAPresetsFixedIssuer_TrustsThatIssuerWhateverWasSent()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PostAsJsonAsync("/api/services", new
        {
            name = "billing CI", preset = "github-actions", issuer = "https://ci.lumen.test", audience = ServicesWorld.Audience,
            claims = new Dictionary<string, string> { ["repository"] = "lumen/billing" }, channelIds = new[] { w.Deploys },
        });

        r.EnsureSuccessStatusCode();
        Assert.Equal("https://token.actions.githubusercontent.com", w.App.Events("ServiceAdded").Last().Str("issuer"));
    }

    [Fact]
    public async Task AddService_WithTheNameOfAnotherService_IsRefused()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PostAsJsonAsync("/api/services", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.Deploys));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task ChangeService_ToAnotherChannel_LetsItPostThere()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.CheckoutApp))).EnsureSuccessStatusCode();

        var r = await w.Post(w.MainBranchToken(), "checkout-app", "Deployed checkout-app 7b41e0d");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task ChangeService_ToAnotherChannel_RecordsServiceChanged()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.CheckoutApp))).EnsureSuccessStatusCode();

        var changed = Assert.Single(w.App.Events("ServiceChanged"));
        Assert.Equal(w.CheckoutApp, changed.Data.GetProperty("channelIds").EnumerateArray().Single().GetInt64());
    }

    [Fact]
    public async Task RemoveService_RecordsServiceRemovedAndTakesItOffTheList()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        (await w.Alex.Http.DeleteAsync($"/api/services/{w.CheckoutAppCi}")).EnsureSuccessStatusCode();

        Assert.Single(w.App.Events("ServiceRemoved"));
        Assert.Empty((await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/services")).GetProperty("services").EnumerateArray());
    }

    [Fact]
    public async Task RemoveService_ItsEarlierPosts_StillNameIt()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d")).EnsureSuccessStatusCode();

        (await w.Alex.Http.DeleteAsync($"/api/services/{w.CheckoutAppCi}")).EnsureSuccessStatusCode();

        var service = (await w.Bootstrap(w.Rosa)).GetProperty("services").EnumerateArray().Single();
        Assert.Equal(("checkout-app CI", true), (service.GetProperty("name").GetString(), service.GetProperty("removed").GetBoolean()));
    }

    [Fact]
    public async Task Services_AfterARebuild_AreAsBefore()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d")).EnsureSuccessStatusCode();
        var before = (await w.AsAdminSeesIt()).GetRawText();

        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, (await w.AsAdminSeesIt()).GetRawText());
    }

    [Fact]
    public async Task Audit_AServicesPost_NamesTheService()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d")).EnsureSuccessStatusCode();

        var said = Wait.Until(async () => (await w.Alex.Http.GetStringAsync("/api/audit")).Contains("checkout-app CI (a service) posted in #deploys."), "the audit to say so");

        await said;
    }
}
