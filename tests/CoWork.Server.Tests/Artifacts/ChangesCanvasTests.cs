using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The built-in Changes kind: an agent opens it in its thread like any kind (CanvasOpened), and its body is the agent's workspace's
/// changes, asked of the agent's runner when someone looks (the Workspace view), again after the agent works, and "waiting for" while the runner
/// is away.</summary>
public class ChangesCanvasTests
{
    static readonly WorkspaceChanges TwoFiles = new("cowork/tax-apis", "main",
    [
        new WorkspaceFileChange("src/tax/levy.ts", "added", 62, 0, Patch: "@@ -0,0 +1,1 @@\n+export const levy = 1"),
        new WorkspaceFileChange("src/tax.ts", "modified", 7, 2, Patch: "@@ -1,2 +1,2 @@\n-a\n+b"),
    ], 69, 2);

    [Fact]
    public async Task Open_ByTheAgentWorkingInTheThread_IsTitledWithItsBranch()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();

        var (text, error) = await t.OpenChanges();

        Assert.False(error, text);
        Assert.StartsWith("Opened changes \"cowork/tax-apis\" beside this thread: canvas 1, version 1.", text);
    }

    [Fact]
    public async Task Open_PutsTheAgentInItsInput_SoItShowsThatAgentsWorkspace()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();

        await t.OpenChanges();

        var e = Assert.Single(t.W.App.Events("CanvasOpened"));
        Assert.Equal(t.Reviewer.AgentId, e.Data.GetProperty("input").GetProperty("agent").GetInt64());
    }

    [Fact]
    public async Task Open_Twice_GivesTheSameCanvas()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        await t.OpenChanges();

        var (text, _) = await t.OpenChanges();

        Assert.StartsWith("There's already a changes \"cowork/tax-apis\" open in this thread with the same key: canvas 1", text);
    }

    [Fact]
    public async Task Changes_WhenSomeoneLooks_AreAskedOfTheAgentsRunnerAgainstTheProjectsBranch()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        await t.OpenChanges();

        await t.Changes(t.W.Alex);

        var asked = Assert.Single(Drain(t.Reviewer.Workspace));
        Assert.Equal((t.Thread, "main", "repository"), (asked.ThreadId, asked.BaseBranch, asked.ThreadWorkspace?.Kind));
    }

    [Fact]
    public async Task Changes_AreWhatTheRunnerAnswered()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        t.Reviewer.Workspace.Changes = _ => TwoFiles;
        await t.OpenChanges();

        var body = await t.Changes(t.W.Alex);

        var changes = body.GetProperty("changes");
        Assert.Equal(("cowork/tax-apis", "main", 2, 69), (changes.GetProperty("branch").GetString(), changes.GetProperty("base").GetString(),
            changes.GetProperty("files").GetArrayLength(), changes.GetProperty("added").GetInt32()));
    }

    [Fact]
    public async Task Changes_LookedAtAgainWhileTheAgentDidNothing_AskTheRunnerOnce()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        await t.OpenChanges();
        await t.Changes(t.W.Alex);

        await t.Changes(t.W.Alex);

        Assert.Equal(1, t.Reviewer.Workspace.Times);
    }

    [Fact]
    public async Task Changes_AfterTheAgentUsedATool_AreAskedOfTheRunnerAgain()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        await t.OpenChanges();
        await t.Changes(t.W.Alex);
        t.Reviewer.Workspace.Changes = _ => TwoFiles;

        await t.Reviewer.UsedATool(t.Thread);
        await Wait.Until(() => t.W.App.Events("ToolCallFinished").Count == 1, "the tool call");
        var body = await t.Changes(t.W.Alex);

        Assert.Equal(2, body.GetProperty("changes").GetProperty("files").GetArrayLength());
    }

    [Fact]
    public async Task Changes_WhenTheRunnerIsAway_SayTheyreWaitingForItWithTheLastChangesItGave()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        t.Reviewer.Workspace.Changes = _ => TwoFiles;
        await t.OpenChanges();
        await t.Changes(t.W.Alex);

        await t.Reviewer.Conn!.StopAsync();
        await Wait.Until(() => !t.W.App.Services.GetRequiredService<RunnerRegistry>().IsOnline(t.Reviewer.AgentId), "the runner to go");
        var body = await t.Changes(t.W.Alex);

        Assert.Equal(("reviewer's runner", 2), (body.GetProperty("waitingFor").GetString(), body.GetProperty("changes").GetProperty("files").GetArrayLength()));
    }

    [Fact]
    public async Task Changes_WhenTheRunnerCanNotAnswer_SayItNeedsUpdating()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        t.Reviewer.Workspace.Changes = null;
        await t.OpenChanges();

        var body = await t.Changes(t.W.Alex);

        Assert.StartsWith("This agent's runner can't show its workspace's changes: it's older than this server.", body.GetProperty("problem").GetString());
    }

    [Fact]
    public async Task Changes_OfAPlan_AreNotFound()
    {
        await using var t = await PlanThread.AQ1LaunchPlanInRosasThread();

        var res = await t.W.Rosa.Http.GetAsync($"/api/canvases/{PlanThread.Q1Launch}/changes");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Read_TellsTheAgentTheFilesChangedAndTheirCounts()
    {
        await using var t = await ChangesThread.ReviewerOnTaxApis();
        t.Reviewer.Workspace.Changes = _ => TwoFiles;
        await t.OpenChanges();

        var (text, _) = await McpCall.Tool(t.W.App, t.Reviewer.Token, "cowork_canvas_read", new { canvasId = 1 }, t.Thread);

        Assert.Contains("cowork/tax-apis against main: 2 files changed, +69 −2", text);
        Assert.Contains("- src/tax/levy.ts (new) +62 −0", text);
    }

    [Fact]
    public async Task Changes_OfATeamAgent_AreAskedOfTheRunnerInItsSandbox()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher compare three tax APIs");
        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "changes", input = new { } });
        Assert.False(error, text);

        await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/canvases/1/changes");

        Assert.Equal(1, t.Box.Workspace.Times);
    }

    static List<ReadWorkspaceChanges> Drain(FakeWorkspace w)
    {
        var list = new List<ReadWorkspaceChanges>();
        while (w.Asked.Reader.TryRead(out var r)) list.Add(r);
        return list;
    }
}

/// <summary>reviewer, Alex's personal agent, works in Alex's thread in #checkout-app (Checkout app's repository, on main): its runner made the
/// thread's worktree on cowork/tax-apis.</summary>
sealed record ChangesThread(TeamAgentWorld W, FakeRunner Reviewer, long Thread) : IAsyncDisposable
{
    public static async Task<ChangesThread> ReviewerOnTaxApis()
    {
        var r = await ReviewerThread.AlexAsksForATable();
        await r.Reviewer.WorkspaceReady(r.Thread, "cowork/tax-apis");
        await Wait.Until(() => r.W.App.Events("ThreadWorkspaceReady").Count == 1, "the workspace");
        return new ChangesThread(r.W, r.Reviewer, r.Thread);
    }

    public Task<(string Text, bool Error)> OpenChanges() =>
        McpCall.Tool(W.App, Reviewer.Token, "cowork_canvas_open", new { kind = "changes", input = new { } }, Thread);

    public async Task<JsonElement> Changes(Person who, long canvas = 1) =>
        await who.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}/changes");

    public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); await W.DisposeAsync(); }
}
