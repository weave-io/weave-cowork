using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Projects;

/// <summary>Only a project's people see it and its channels, and every way in is checked: the bootstrap, the feed, posting, the settings, the
/// boundary, the hub. Rosa is a contributor in Checkout app; Jo isn't in it.</summary>
public class ProjectVisibilityTests
{
    static Task<ProjectWorld> CheckoutApp() => ProjectWorld.CheckoutApp(standup: true);

    static Task<JsonElement> Bootstrap(Person who) => who.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

    [Fact]
    public async Task Bootstrap_ForAContributor_ListsTheProject()
    {
        await using var w = await CheckoutApp();

        var boot = await Bootstrap(w.Rosa);

        Assert.Equal("Checkout app", boot.GetProperty("projects")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task Bootstrap_ForAContributor_SaysTheyCanNotEditTheProject()
    {
        await using var w = await CheckoutApp();

        var boot = await Bootstrap(w.Rosa);

        Assert.False(boot.GetProperty("projects")[0].GetProperty("canEdit").GetBoolean());
    }

    [Fact]
    public async Task Bootstrap_ForAContributor_ListsTheProjectsChannelsAndThoseOutsideAnyProject()
    {
        await using var w = await CheckoutApp();

        var boot = await Bootstrap(w.Rosa);

        var channels = boot.GetProperty("channels").EnumerateArray()
            .Select(x => (x.GetProperty("name").GetString(), x.GetProperty("projectId").ValueKind == JsonValueKind.Null ? (long?)null : x.GetProperty("projectId").GetInt64())).ToList();
        Assert.Contains(("checkout-app", (long?)w.Project), channels);
        Assert.Contains(("checkout-standup", (long?)w.Project), channels);
        Assert.Contains(("general", (long?)null), channels);
    }

    [Fact]
    public async Task Bootstrap_ForSomeoneOutsideTheProject_ListsNoProject()
    {
        await using var w = await CheckoutApp();

        var boot = await Bootstrap(w.Jo);

        Assert.Empty(boot.GetProperty("projects").EnumerateArray());
    }

    [Fact]
    public async Task Bootstrap_ForSomeoneOutsideTheProject_ListsOnlyChannelsOutsideIt()
    {
        await using var w = await CheckoutApp();

        var boot = await Bootstrap(w.Jo);

        Assert.Equal(new[] { "general" }, boot.GetProperty("channels").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Feed_ForSomeoneOutsideTheProject_IsNotFound()
    {
        await using var w = await CheckoutApp();

        var r = await w.Jo.Http.GetAsync($"/api/channels/{w.Channel}/posts");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Post_BySomeoneOutsideTheProject_IsNotFound()
    {
        await using var w = await CheckoutApp();

        var r = await w.Jo.Http.PostAsJsonAsync($"/api/channels/{w.Channel}/posts", new { body = "hello?" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ProjectSettings_ForSomeoneOutsideTheProject_AreNotFound()
    {
        await using var w = await CheckoutApp();

        var r = await w.Jo.Http.GetAsync($"/api/projects/{w.Project}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Boundary_ForSomeoneOutsideTheProject_IsNotFound()
    {
        await using var w = await CheckoutApp();

        var r = await w.Jo.Http.GetAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}/boundary");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Subscribe_BySomeoneOutsideTheProject_IsRefused()
    {
        await using var w = await CheckoutApp();
        await using var hub = w.Jo.Hub();
        await hub.StartAsync();

        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("Subscribe", w.Channel));
    }

    [Fact]
    public async Task Subscribe_ByAContributor_Succeeds()
    {
        await using var w = await CheckoutApp();
        await using var hub = w.Rosa.Hub();
        await hub.StartAsync();

        var subscribe = await Record.ExceptionAsync(() => hub.InvokeAsync("Subscribe", w.Channel));

        Assert.Null(subscribe);
    }

    [Fact]
    public async Task Feed_ForAContributor_IsOk()
    {
        await using var w = await CheckoutApp();

        var r = await w.Rosa.Http.GetAsync($"/api/channels/{w.Channel}/posts");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Feed_ForSomeoneWhoJoinedTheProject_IsOk()
    {
        await using var w = await CheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        var r = await w.Jo.Http.GetAsync($"/api/channels/{w.Channel}/posts");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
