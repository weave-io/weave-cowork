using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>A service isn't a member: a member is a person or an agent, nothing else. It has a row in members only so its posts have an author,
/// so every place that lists members, resolves one or adds one somewhere leaves it out.</summary>
public class ServiceIsNotAMemberTests
{
    [Fact]
    public async Task Bootstrap_Members_LeaveTheServiceOut()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var members = (await w.Bootstrap(w.Rosa)).GetProperty("members").EnumerateArray().Select(m => m.GetProperty("id").GetInt64());

        Assert.DoesNotContain(w.CheckoutAppCi, members);
    }

    [Fact]
    public async Task Bootstrap_Services_SayWhereTheServiceMayPost()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var service = (await w.Bootstrap(w.Rosa)).GetProperty("services").EnumerateArray().Single();

        Assert.Equal((w.CheckoutAppCi, "checkout-app CI", w.Deploys), (service.GetProperty("id").GetInt64(), service.GetProperty("name").GetString(), service.GetProperty("channelIds").EnumerateArray().Single().GetInt64()));
    }

    [Fact]
    public async Task Bootstrap_Services_LeaveOutAPrivateChannelTheCallerCantSee()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var releases = await w.Alex.Channel("releases", priv: true);
        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.Deploys, releases))).EnsureSuccessStatusCode();

        var service = (await w.Bootstrap(w.Rosa)).GetProperty("services").EnumerateArray().Single();

        Assert.Equal([w.Deploys], service.GetProperty("channelIds").EnumerateArray().Select(c => c.GetInt64()));
    }

    [Fact]
    public async Task AddToChannel_TheService_IsNotFound()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PutAsync($"/api/channels/{w.CheckoutApp}/members/{w.CheckoutAppCi}", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task AddToProject_TheService_IsNotFound()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var project = (await (await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Payments" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var r = await w.Alex.Http.PutAsJsonAsync($"/api/projects/{project}/members/{w.CheckoutAppCi}", new { role = "member" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task EnableInProject_TheService_IsNotFound()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var project = (await (await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Payments" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var r = await w.Alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{w.CheckoutAppCi}", new { takesWorkFrom = "members" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ChangeRole_OfTheService_IsNotFound()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Alex.Http.PutAsJsonAsync($"/api/people/{w.CheckoutAppCi}/role", new { role = "admin" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ChannelAudience_AfterTheServicePosted_DoesntHaveTheService()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d")).EnsureSuccessStatusCode();

        var deploys = (await w.Bootstrap(w.Rosa)).GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == w.Deploys);

        Assert.DoesNotContain(w.CheckoutAppCi, deploys.GetProperty("memberIds").EnumerateArray().Select(m => m.GetInt64()));
    }

    [Fact]
    public async Task ReadChannel_AnAgentReadingTheServicesPost_IsToldItsAService()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var fixer = await FakeRunner.Enrol(w.App, w.Alex, "fixer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Deploys}/members/{fixer.AgentId}", null)).EnsureSuccessStatusCode();
        (await w.Post(w.MainBranchToken(), "deploys", "Deploy of checkout-app 7b41e0d failed at migrate")).EnsureSuccessStatusCode();
        var asked = await w.Alex.Post(w.Deploys, "@fixer look at the failed deploy");

        var (text, _) = await McpCall.Tool(w.App, fixer.Token, "cowork_read_channel", new { channel = "deploys" }, asked.GetProperty("id").GetInt64());

        Assert.Contains("checkout-app CI (a service): Deploy of checkout-app 7b41e0d failed at migrate", text);
        await fixer.DisposeAsync();
    }
}
