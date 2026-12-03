using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>Adding a personal agent to a project: its owner who leads the project, or an admin, adds it; a lead who isn't its owner may only
/// narrow whom it takes work from; once added it is in all the project's channels. Alex is admin, lead and reviewer's owner.</summary>
public class ProjectAgentTests
{
    static Task<HttpResponseMessage> SetTakesWorkFrom(Person who, ProjectWorld w, string grant) =>
        who.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}", new { takesWorkFrom = grant });

    static async Task MakeRosaLead(ProjectWorld w) =>
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

    [Fact]
    public async Task AddAgent_ToAProject_PutsItInTheProjectsChannels()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        (await SetTakesWorkFrom(w.Alex, w, "members")).EnsureSuccessStatusCode();

        var channel = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("channels").EnumerateArray().First(x => x.GetProperty("id").GetInt64() == w.Channel);
        Assert.Contains(w.Reviewer.AgentId, channel.GetProperty("memberIds").EnumerateArray().Select(x => x.GetInt64()));
    }

    [Fact]
    public async Task AddAgent_ByAContributor_IsForbidden()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        var r = await SetTakesWorkFrom(w.Rosa, w, "members");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task AddAgent_ByALeadWhoIsNotItsOwner_IsForbidden()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);
        await MakeRosaLead(w);

        var r = await SetTakesWorkFrom(w.Rosa, w, "members");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task NarrowToOwnerOnly_ByALeadWhoIsNotItsOwner_IsAllowed()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true, reviewerTakesWorkFrom: "members");
        await MakeRosaLead(w);

        var r = await SetTakesWorkFrom(w.Rosa, w, "owner");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
