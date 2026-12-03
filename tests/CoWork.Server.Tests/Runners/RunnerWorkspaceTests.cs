using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Runners;

/// <summary>The workspace a runner is told with each delivery (the project's repository, or the agent folder outside a project), and what the
/// runner reports back about where it made the thread's worktree.</summary>
public class RunnerWorkspaceTests
{
    /// <summary>Checkout app (a repository at /srv/git/checkout-app.git on main) with reviewer taking work from its members.</summary>
    static Task<ProjectWorld> ReviewerInCheckoutApp() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    /// <summary>Rosa asks reviewer for notes in #checkout-app; returns the thread and what reviewer's runner is given.</summary>
    static async Task<(long Thread, DeliverMessage Delivery)> RosaAsksForNotes(ProjectWorld w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer write notes about the tax step")).GetProperty("id").GetInt64();
        return (thread, await w.Reviewer.NextDelivery());
    }

    /// <summary>reviewer's runner says it made the thread's worktree in /data/repos/checkout-app and ends its turn.</summary>
    static async Task TheRunnerReportsItsWorktree(ProjectWorld w, long thread, DeliverMessage d)
    {
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.Workspace, "/data/repos/checkout-app", null, d.ThreadWorkspace!.Branch, null, "worktree",
            WorkspaceId: d.ThreadWorkspace.WorkspaceId));
        await w.Reviewer.End(thread);
    }

    static async Task<JsonElement> ThreadWorkspaceAsRosaSeesIt(ProjectWorld w, long thread) =>
        (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0].GetProperty("workspace");

    [Fact]
    public async Task Delivery_InAProject_NamesTheProject()
    {
        await using var w = await ReviewerInCheckoutApp();

        var (_, d) = await RosaAsksForNotes(w);

        Assert.Equal(w.Project, d.ProjectId);
    }

    [Fact]
    public async Task Delivery_InAProject_NamesTheRepositoryToCloneAndItsBranch()
    {
        await using var w = await ReviewerInCheckoutApp();

        var (_, d) = await RosaAsksForNotes(w);

        Assert.Equal(("repository", "/srv/git/checkout-app.git", "main"), (d.ThreadWorkspace!.Kind, d.ThreadWorkspace.Url, d.ThreadWorkspace.BaseBranch));
    }

    [Fact]
    public async Task Delivery_OutsideAProject_NamesTheAgentFolder()
    {
        await using var w = await ReviewerInCheckoutApp();
        var general = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'");
        (await w.Alex.Http.PutAsync($"/api/channels/{general}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();

        await w.Alex.Post(general, "@reviewer hello");

        var d = await w.Reviewer.NextDelivery();
        Assert.Equal<(long?, ThreadWorkspace?, string)>((null, null, "/tmp"), (d.ProjectId, d.ThreadWorkspace, d.Workspace));
    }

    [Fact]
    public async Task WorkspaceReport_ShowsTheThreadsBranchInAWorktree()
    {
        await using var w = await ReviewerInCheckoutApp();
        var (thread, d) = await RosaAsksForNotes(w);

        await TheRunnerReportsItsWorktree(w, thread, d);

        var ws = await ThreadWorkspaceAsRosaSeesIt(w, thread);
        Assert.Equal(($"cowork/write-notes-about-the-tax-{thread}", "worktree"), (ws.GetProperty("branch").GetString(), ws.GetProperty("place").GetString()));
    }

    [Fact]
    public async Task WorkspaceReport_ShowsTheRunnersMachine()
    {
        await using var w = await ReviewerInCheckoutApp();
        var (thread, d) = await RosaAsksForNotes(w);

        await TheRunnerReportsItsWorktree(w, thread, d);

        Assert.Equal("testbox", (await ThreadWorkspaceAsRosaSeesIt(w, thread)).GetProperty("host").GetString());
    }

    [Fact]
    public async Task WorkspaceReport_FromAPersonalAgentsRunner_ShowsTheThreadUnsandboxed()
    {
        await using var w = await ReviewerInCheckoutApp();
        var (thread, d) = await RosaAsksForNotes(w);

        await TheRunnerReportsItsWorktree(w, thread, d);

        Assert.False((await ThreadWorkspaceAsRosaSeesIt(w, thread)).GetProperty("sandboxed").GetBoolean());
    }

    [Fact]
    public async Task WorkspaceReport_AddsTheMachineToTheRepositorysPlacesInTheProjectSettings()
    {
        await using var w = await ReviewerInCheckoutApp();
        var (thread, d) = await RosaAsksForNotes(w);

        await TheRunnerReportsItsWorktree(w, thread, d);

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}");
        Assert.Equal("testbox", settings.GetProperty("workspaces")[0].GetProperty("places")[0].GetProperty("host").GetString());
    }
}
