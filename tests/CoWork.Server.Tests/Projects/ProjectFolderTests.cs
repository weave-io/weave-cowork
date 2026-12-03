using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>A project folder is on one machine: a personal agent whose runner is elsewhere can't reach it (and its boundary says so); one on
/// the runner's machine is the thread's workspace. reviewer's runner is on testbox.</summary>
public class ProjectFolderTests
{
    /// <summary>Checkout app with only the folder `specs` at /srv/specs on build-02, and reviewer taking work from its members.</summary>
    static Task<ProjectWorld> SpecsOnBuild02() =>
        ProjectWorld.CheckoutApp(new { kind = "folder", name = "specs", path = "/srv/specs", host = "build-02" }, standup: true, reviewerTakesWorkFrom: "members");

    [Fact]
    public async Task Delivery_WhenTheProjectsFolderIsOnAnotherMachine_GivesNoWorkspace()
    {
        await using var w = await SpecsOnBuild02();

        await w.Rosa.Post(w.Channel, "@reviewer read the specs");

        Assert.Equal("none", (await w.Reviewer.NextDelivery()).ThreadWorkspace!.Kind);
    }

    [Fact]
    public async Task Boundary_WhenTheProjectsFolderIsOnAnotherMachine_SaysItCanNotReachIt()
    {
        await using var w = await SpecsOnBuild02();

        var boundary = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}/boundary");

        Assert.Contains("Can't reach `specs`: that folder is on build-02.", AgentBoundaryTests.Line(boundary, "worksOn"));
    }

    [Fact]
    public async Task Delivery_WhenAFolderIsOnTheRunnersMachine_GivesThatFolder()
    {
        await using var w = await SpecsOnBuild02();
        (await w.Alex.Http.PostAsJsonAsync($"/api/projects/{w.Project}/workspaces", new { kind = "folder", name = "local", path = "/srv/local", host = "testbox" })).EnsureSuccessStatusCode();

        await w.Sam.Post(w.Channel, "@reviewer and now?");

        var workspace = (await w.Reviewer.NextDelivery()).ThreadWorkspace!;
        Assert.Equal(("folder", "/srv/local"), (workspace.Kind, workspace.Path));
    }
}
