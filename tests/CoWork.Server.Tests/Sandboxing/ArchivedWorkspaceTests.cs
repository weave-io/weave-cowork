using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Projects;

/// <summary>A done thread's workspace (its sandbox's volume) is deleted once the retention time has passed, the pool looking for changes on its
/// branch first: with changes, the pool keeps it. The admin sets the retention time; the server checks every second.</summary>
public class WorkspaceRetentionTests
{
    /// <summary><paramref name="who"/> asks the researcher <paramref name="text"/>; it resolves the thread, its turn ends, and its sandbox is
    /// suspended. Returns the sandbox's spec.</summary>
    static async Task<SandboxSpec> ADoneThreadWithItsSandboxSuspended(TeamAgentWorld w, Person who, string text)
    {
        var (thread, create) = await w.Ask(who, text);
        await using (var box = await w.Start(create.Spec))
        {
            await box.NextDelivery();
            await McpCall.Tool(w.App, create.Spec.ThreadToken, "cowork_resolve_thread", new { summary = "Done: " + text });
            await box.End();
            await Wait.Until(async () => await ThreadStatusReader.StateOf(w.Rosa, thread) == "done", "done");
        }
        await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 0);
        await w.Pool.Report((await w.Pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
        return create.Spec;
    }

    /// <summary>The server's check for done threads past the retention time, run now.</summary>
    static Task Retire(TeamAgentWorld w, int retentionSeconds) => w.App.Services.GetRequiredService<Sandboxes>().Retire(retentionSeconds);

    static string? SandboxState(TeamAgentWorld w, SandboxSpec spec) =>
        w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(spec.SandboxId) });

    static JsonElement OutcomeBranch(TeamAgentWorld w, SandboxSpec spec) => ThreadStatusReader.Outcome(w.App, spec.ThreadId).GetProperty("branch");

    static int DeleteRequests(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='SandboxDeleteRequested'");

    /// <summary>Rosa's thread about the cart is done and past the retention time; the pool has been asked to delete its volume.</summary>
    static async Task<(SandboxSpec Spec, DeleteSandbox Delete)> ADeleteAskedForRosasThread(TeamAgentWorld w)
    {
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");
        await Retire(w, 0);
        return (spec, await w.Pool.Next<DeleteSandbox>());
    }

    const string KeptBecause = "cowork/fix-the-rounding-3 has 1 commit not on main, so its volume is kept";

    /// <summary>The pool answers the delete for Rosa's thread: its branch has a commit, so its volume is kept.</summary>
    static async Task<SandboxSpec> AVolumeKeptForItsChanges(TeamAgentWorld w)
    {
        var (spec, delete) = await ADeleteAskedForRosasThread(w);
        await w.Pool.Conn!.InvokeAsync("Report", new SandboxStateReport(delete.SandboxId, SandboxStates.Kept, KeptBecause));
        await Wait.Until(() => SandboxState(w, spec) == "kept", "kept");
        return spec;
    }

    /// <summary>The pool answers the delete for Rosa's thread: deleted.</summary>
    static async Task<SandboxSpec> AVolumeDeleted(TeamAgentWorld w)
    {
        var (spec, delete) = await ADeleteAskedForRosasThread(w);
        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);
        await Wait.Until(() => SandboxState(w, spec) == "deleted", "deleted");
        return spec;
    }

    [Fact]
    public async Task SetRetention_BySomeoneNotAnAdmin_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var r = await w.Rosa.Http.PutAsJsonAsync("/api/settings/sandboxes", new { retentionSeconds = 5 });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task SetRetention_ByAnAdmin_DeletesADoneThreadsVolumeOnceThatTimeHasPassed()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { retentionSeconds = 5 })).EnsureSuccessStatusCode();

        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<DeleteSandbox>(seconds: 30)).SandboxId);
    }

    [Fact]
    public async Task Retire_ADoneThreadPastTheRetentionTime_AsksThePoolToDeleteItsVolumeUnlessItsBranchHasChanges()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        await Retire(w, 0);

        var delete = await w.Pool.Next<DeleteSandbox>();
        Assert.Equal((spec.SandboxId, true, "cowork-sandbox-opencode:2.4.1", "main"), (delete.SandboxId, delete.KeepIfChanged, delete.Image, delete.BaseBranch));
    }

    [Fact]
    public async Task Retire_ADoneThreadWithinTheRetentionTime_LeavesItsVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        await Retire(w, 3600);

        Assert.Equal(0, DeleteRequests(w));
    }

    [Fact]
    public async Task Retire_AfterTheVolumeIsDeleted_DoesNotAskAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AVolumeDeleted(w);

        await Retire(w, 0);

        Assert.Equal(1, DeleteRequests(w));
    }

    [Fact]
    public async Task DeletedReport_ShowsTheBranchDeletedOnTheOutcome()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await AVolumeDeleted(w);

        Assert.Equal("deleted", OutcomeBranch(w, spec).GetProperty("state").GetString());
    }

    [Fact]
    public async Task DeletedReport_MarksTheSandboxDeleted()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await AVolumeDeleted(w);

        Assert.Equal("deleted", SandboxState(w, spec));
    }

    [Fact]
    public async Task KeptReport_MarksTheSandboxKept()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await AVolumeKeptForItsChanges(w);

        Assert.Equal("kept", SandboxState(w, spec));
    }

    [Fact]
    public async Task KeptReport_ShowsWhyTheBranchIsKeptOnTheOutcome()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await AVolumeKeptForItsChanges(w);

        var branch = OutcomeBranch(w, spec);
        Assert.Equal(("kept", KeptBecause), (branch.GetProperty("state").GetString(), branch.GetProperty("reason").GetString()));
    }

    /// <summary>A reply in a thread whose volume was deleted starts its sandbox afresh, on a new volume.</summary>
    [Fact]
    public async Task Reply_InAThreadWhoseVolumeWasDeleted_CreatesItsSandboxAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await AVolumeDeleted(w);

        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }
}
