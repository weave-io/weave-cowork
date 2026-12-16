using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

using CoWork.Server.Tests.Projects;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>Retire an archived thread's sandbox (Sandboxing, thread archive slice 3): once a thread is archived, its stopped sandbox's workspace (its
/// volume) is deleted, the pool looking for changes on its branch first: with changes, the pool keeps it. The server checks every second. A done
/// thread nobody archived keeps its volume (the timers of slice 4 archive it).</summary>
public class ArchivedWorkspaceTests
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

    /// <summary>The server's check for archived threads' stopped sandboxes, run now.</summary>
    static Task Retire(TeamAgentWorld w) => w.App.Services.GetRequiredService<Sandboxes>().RetireArchived();

    static async Task Archive(TeamAgentWorld w, Person who, SandboxSpec spec) =>
        (await who.Http.PostAsync($"/api/threads/{spec.ThreadId}/archive", null)).EnsureSuccessStatusCode();

    static string? SandboxState(TeamAgentWorld w, SandboxSpec spec) =>
        w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(spec.SandboxId) });

    static JsonElement OutcomeBranch(TeamAgentWorld w, SandboxSpec spec) => ThreadStatusReader.Outcome(w.App, spec.ThreadId).GetProperty("branch");

    static int DeleteRequests(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='SandboxDeleteRequested'");

    /// <summary>Rosa archived her done thread about the cart; the pool has been asked to delete its volume.</summary>
    static async Task<(SandboxSpec Spec, DeleteSandbox Delete)> ADeleteAskedForRosasThread(TeamAgentWorld w)
    {
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");
        await Archive(w, w.Rosa, spec);
        return (spec, await w.Pool.Next<DeleteSandbox>());
    }

    const string KeptBecause = "cowork/fix-the-rounding-3 has 1 commit not on main, so its volume is kept";

    /// <summary>The pool answers the delete for Rosa's thread: its branch has a commit, so its volume is kept.</summary>
    internal static async Task<SandboxSpec> AVolumeKeptForItsChanges(TeamAgentWorld w)
    {
        var (spec, delete) = await ADeleteAskedForRosasThread(w);
        await w.Pool.Conn!.InvokeAsync("Report", new SandboxStateReport(delete.SandboxId, SandboxStates.Kept, KeptBecause));
        await Wait.Until(() => SandboxState(w, spec) == "kept", "kept");
        return spec;
    }

    /// <summary>The pool answers the delete for Rosa's thread: deleted.</summary>
    internal static async Task<SandboxSpec> AVolumeDeleted(TeamAgentWorld w)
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
    public async Task Archive_ADoneThread_HasItsStoppedSandboxsVolumeDeleted()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        await Archive(w, w.Rosa, spec);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<DeleteSandbox>(seconds: 30)).SandboxId);
    }

    [Fact]
    public async Task RetireArchived_AsksThePoolToDeleteTheVolumeUnlessItsBranchHasChanges()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        await Archive(w, w.Rosa, spec);

        var delete = await w.Pool.Next<DeleteSandbox>();
        Assert.Equal((spec.SandboxId, true, "cowork-sandbox-opencode:2.4.1", "main"), (delete.SandboxId, delete.KeepIfChanged, delete.Image, delete.BaseBranch));
    }

    [Fact]
    public async Task RetireArchived_SaysTheVolumeGoesBecauseTheThreadWasArchived()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");

        await Archive(w, w.Rosa, spec);
        await w.Pool.Next<DeleteSandbox>();

        Assert.Equal("archived", w.App.Events("SandboxDeleteRequested").Single().Str("because"));
    }

    [Fact]
    public async Task RetireArchived_ADoneThreadNobodyArchived_LeavesItsVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");
        w.App.Sql().Execute("UPDATE threads SET resolved_at=resolved_at-@days WHERE root_id=@t", new { days = 8 * 24 * 3600 * 1000L, t = spec.ThreadId });     // done 8 days ago

        await Retire(w);

        Assert.Equal(0, DeleteRequests(w));
    }

    [Fact]
    public async Task RetireArchived_AnArchivedThreadsSandboxStillRunning_LeavesItUntilItHasStopped()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, create) = await w.Ask(w.Rosa, "@researcher look at the cart");
        await using var box = await w.Start(create.Spec);
        await box.NextDelivery();
        await box.End();
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
        await Archive(w, w.Rosa, create.Spec);

        await Retire(w);

        Assert.Equal((0, "running"), (DeleteRequests(w), SandboxState(w, create.Spec)));
    }

    [Fact]
    public async Task RetireArchived_AfterTheVolumeIsDeleted_DoesNotAskAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AVolumeDeleted(w);

        await Retire(w);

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

    /// <summary>A reply in a done thread whose volume the old retention deleted (it was never archived) starts its sandbox afresh, on a new volume.</summary>
    [Fact]
    public async Task Reply_InAThreadWhoseVolumeTheOldRetentionDeleted_CreatesItsSandboxAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsSandboxSuspended(w, w.Rosa, "@researcher look at the cart");
        await OldRetention.VolumeDeleted(w, spec);

        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }
}
