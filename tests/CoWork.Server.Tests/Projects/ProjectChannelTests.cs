using System.Net;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>A project's channels: moving a channel in or out changes who sees it, and only a lead of the project it is in moves it out; a
/// channel made in a project needs someone in it. Rosa is a lead, Sam a contributor, Jo outside the project.</summary>
public class ProjectChannelTests
{
    static async Task<ProjectWorld> RosaLeadsCheckoutApp()
    {
        var w = await ProjectWorld.CheckoutApp(standup: true);
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();
        return w;
    }

    static Task<HttpResponseMessage> Move(Person who, long channel, long? project) => who.Http.PutAsJsonAsync($"/api/channels/{channel}/project", new { projectId = project });

    /// <summary>#lounge, made outside any project, moved into Checkout app by Alex.</summary>
    static async Task<long> LoungeMovedIn(ProjectWorld w)
    {
        var lounge = await w.Alex.Channel("lounge");
        (await Move(w.Alex, lounge, w.Project)).EnsureSuccessStatusCode();
        return lounge;
    }

    [Fact]
    public async Task MoveChannel_IntoAProject_HidesItFromThoseOutsideIt()
    {
        await using var w = await RosaLeadsCheckoutApp();

        var lounge = await LoungeMovedIn(w);

        Assert.Equal(HttpStatusCode.NotFound, (await w.Jo.Http.GetAsync($"/api/channels/{lounge}/posts")).StatusCode);
    }

    [Fact]
    public async Task MoveChannel_IntoAProject_ShowsItToItsContributors()
    {
        await using var w = await RosaLeadsCheckoutApp();

        var lounge = await LoungeMovedIn(w);

        Assert.Equal(HttpStatusCode.OK, (await w.Sam.Http.GetAsync($"/api/channels/{lounge}/posts")).StatusCode);
    }

    [Fact]
    public async Task MoveChannelOut_ByAContributor_IsForbidden()
    {
        await using var w = await RosaLeadsCheckoutApp();
        var lounge = await LoungeMovedIn(w);

        var r = await Move(w.Sam, lounge, null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task MoveChannelOut_ByALeadOfItsProject_ShowsItToEveryoneAgain()
    {
        await using var w = await RosaLeadsCheckoutApp();
        var lounge = await LoungeMovedIn(w);

        (await Move(w.Rosa, lounge, null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.OK, (await w.Jo.Http.GetAsync($"/api/channels/{lounge}/posts")).StatusCode);
    }

    [Fact]
    public async Task CreateChannel_InAProjectBySomeoneOutsideIt_IsNotFound()
    {
        await using var w = await RosaLeadsCheckoutApp();

        var r = await w.Jo.Http.PostAsJsonAsync("/api/channels", new { name = "jo-room", projectId = w.Project });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task CreateChannel_InAProjectByAContributor_IsOk()
    {
        await using var w = await RosaLeadsCheckoutApp();

        var r = await w.Sam.Http.PostAsJsonAsync("/api/channels", new { name = "sam-room", projectId = w.Project });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
