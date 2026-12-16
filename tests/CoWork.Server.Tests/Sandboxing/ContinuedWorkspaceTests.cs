using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using CoWork.Server.Tests.Projects;
using static CoWork.Server.Tests.Sandboxing.ArchivedWorkspaceTests;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A thread that continues an archived one (Continue in a new thread) works on its branch in a new sandbox. When the archived thread's
/// volume was kept for its changes, that branch may exist only there (its commits were never pushed), so the new sandbox starts from it: the
/// pool is told which sandbox's kept volume has the branch, and the new sandbox waits for the pool that has it, as a resume waits for its own.
/// Once it has started from it, the kept volume is deleted unless it has changes not committed (Free a continued thread's kept volume). With
/// no kept volume, or a pool from before the pool protocol's version 2, the branch starts as before: from the repository's, or the project's.</summary>
public class ContinuedWorkspaceTests
{
    /// <summary>Sam continues the archived thread, asking the researcher again.</summary>
    static async Task SamContinues(TeamAgentWorld w, SandboxSpec archived) =>
        (await w.Sam.Http.PostAsJsonAsync($"/api/threads/{archived.ThreadId}/continue", new { body = "@researcher GBP refunds are sent twice again" })).EnsureSuccessStatusCode();

    [Fact]
    public async Task Continue_AThreadWhoseVolumeWasKept_StartsTheNewSandboxFromThatVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);

        await SamContinues(w, archived);

        Assert.Equal(archived.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    [Fact]
    public async Task Continue_AThreadWhoseVolumeWasDeleted_StartsTheNewSandboxFromTheBranchAlone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeDeleted(w);

        await SamContinues(w, archived);

        Assert.Null((await w.Pool.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    [Fact]
    public async Task Continue_WhileAnotherPoolHasMoreRoom_PlacesTheNewSandboxOnThePoolWithTheKeptVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await using var roomier = await FakePool.Enrol(w.App, w.Alex, slots: 4);

        await SamContinues(w, archived);

        Assert.Equal(archived.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    [Fact]
    public async Task Continue_WhileThePoolWithTheKeptVolumeIsOffline_PlacesNothingOnAnotherPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await using var other = await FakePool.Enrol(w.App, w.Alex);
        await w.Pool.GoOffline();

        await SamContinues(w, archived);
        await w.App.Services.GetRequiredService<Sandboxes>().PlaceWaiting();

        Assert.False(other.HasMore);
    }

    [Fact]
    public async Task Continue_WhileThePoolWithTheKeptVolumeIsOffline_SaysItWaitsForThatPoolAndWhy()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await w.Pool.GoOffline();

        await SamContinues(w, archived);

        Assert.Equal($"Waiting for {w.Pool.Name} to come back online: it has the archived thread's workspace", WaitingLine(w, archived));
    }

    [Fact]
    public async Task Continue_WhenThePoolWithTheKeptVolumeComesBack_StartsTheNewSandboxThereFromThatVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await w.Pool.GoOffline();
        await SamContinues(w, archived);

        await w.Pool.ComeBack();

        Assert.Equal(archived.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    [Fact]
    public async Task Continue_OnAPoolFromBeforeVersions_StartsTheNewSandboxFromTheBranchAlone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await w.Pool.GoOffline();
        await w.Pool.ComeBack(protocol: null);

        await SamContinues(w, archived);

        Assert.Null((await w.Pool.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    // ---- Free a continued thread's kept volume ----

    /// <summary>Sam continued the archived thread; its new sandbox, started from the kept volume, runs.</summary>
    static async Task<(SandboxSpec Archived, SandboxSpec Continuing)> TheNewSandboxStartedFromTheKeptVolume(TeamAgentWorld w)
    {
        var archived = await AVolumeKeptForItsChanges(w);
        await SamContinues(w, archived);
        var create = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        return (archived, create.Spec);
    }

    [Fact]
    public async Task NewSandboxStarted_FromAKeptVolume_HasThatVolumeDeletedUnlessItHasChangesNotCommitted()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (archived, _) = await TheNewSandboxStartedFromTheKeptVolume(w);

        var delete = await w.Pool.Next<DeleteSandbox>();

        Assert.Equal((archived.SandboxId, true, true), (delete.SandboxId, delete.KeepIfChanged, delete.CommitsCopied));
    }

    [Fact]
    public async Task NewSandboxStarted_FromAKeptVolume_SaysTheVolumeGoesBecauseTheThreadWasContinued()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (archived, _) = await TheNewSandboxStartedFromTheKeptVolume(w);

        await w.Pool.Next<DeleteSandbox>();

        Assert.Equal("continued", w.App.Events("SandboxDeleteRequested").Last().Str("because"));
    }

    [Fact]
    public async Task KeptVolume_KeptAgainForChangesNotCommitted_IsNotAskedAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (archived, _) = await TheNewSandboxStartedFromTheKeptVolume(w);
        await w.Pool.Report((await w.Pool.Next<DeleteSandbox>()).SandboxId, SandboxStates.Kept, "cowork/x has 1 changed file not committed, so its volume is kept");
        await Wait.Until(() => w.App.Events("SandboxKept").Count == 2, "kept again");

        await w.App.Services.GetRequiredService<Sandboxes>().FreeContinued();

        Assert.False(w.Pool.HasMore);
    }

    [Fact]
    public async Task DeletedReport_AfterTheThreadWasContinued_ShowsTheBranchGoingOnInTheArchivedThreadsOutcome()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (archived, _) = await TheNewSandboxStartedFromTheKeptVolume(w);

        await w.Pool.Report((await w.Pool.Next<DeleteSandbox>()).SandboxId, SandboxStates.Deleted);
        await Wait.Until(() => w.App.Events("SandboxDeleted").Count == 1, "deleted");

        var branch = ThreadStatusReader.Outcome(w.App, archived.ThreadId).GetProperty("branch");
        Assert.Equal(("kept", "its commits went on in the thread that continues it"), (branch.GetProperty("state").GetString(), branch.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task KeptVolume_WhenNothingStartedFromIt_IsLeft()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AVolumeKeptForItsChanges(w);

        await w.App.Services.GetRequiredService<Sandboxes>().FreeContinued();

        Assert.False(w.Pool.HasMore);
    }

    // ---- The pool with the kept volume removed ----

    [Fact]
    public async Task Continue_WhileThePoolWithTheKeptVolumeIsOffline_MarksItsCardAsStartingFromTheArchivedThreadsWorkspace()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await w.Pool.GoOffline();

        await SamContinues(w, archived);

        Assert.True(ContinuingCard(w, archived).GetProperty("continues").GetBoolean());
    }

    static async Task Remove(TeamAgentWorld w, FakePool pool) => (await w.Alex.Http.DeleteAsync($"/api/pools/{pool.PoolId}")).EnsureSuccessStatusCode();

    [Fact]
    public async Task Continue_AfterThePoolWithTheKeptVolumeWasRemoved_SaysTheWorkNeverPushedWentWithThatPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await Remove(w, w.Pool);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        await SamContinues(w, archived);

        Assert.Equal(w.Pool.Name, ContinuingCard(w, archived).GetProperty("keptLost").GetString());
    }

    [Fact]
    public async Task Continue_AfterThePoolOfAVolumeDeletedWithNoChangesWasRemoved_SaysNothingWentWithIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeDeleted(w);
        await Remove(w, w.Pool);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        await SamContinues(w, archived);

        Assert.False(ContinuingCard(w, archived).TryGetProperty("keptLost", out _));
    }

    /// <summary>Sam continued the archived thread while the pool with its kept volume was offline: the new sandbox waits for it.</summary>
    static async Task<SandboxSpec> AContinuationWaitingForTheKeptVolumesOfflinePool(TeamAgentWorld w)
    {
        var archived = await AVolumeKeptForItsChanges(w);
        await w.Pool.GoOffline();
        await SamContinues(w, archived);
        return archived;
    }

    [Fact]
    public async Task RemovingThePoolWithTheKeptVolume_WhileTheContinuationWaitsForIt_SaysTheWorkNeverPushedWentWithThatPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AContinuationWaitingForTheKeptVolumesOfflinePool(w);

        await Remove(w, w.Pool);

        Assert.Equal(w.Pool.Name, ContinuingCard(w, archived).GetProperty("keptLost").GetString());
    }

    [Fact]
    public async Task RemovingThePoolWithTheKeptVolume_WhileTheContinuationWaitsForIt_StopsWaitingForThatPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AContinuationWaitingForTheKeptVolumesOfflinePool(w);

        await Remove(w, w.Pool);

        var card = ContinuingCard(w, archived);
        Assert.Equal(("No pool is connected to this server yet", false), (card.GetProperty("waiting").GetString(), card.TryGetProperty("offline", out _)));
    }

    [Fact]
    public async Task RemovingThePoolWithTheKeptVolume_WhileTheContinuationWaitsForIt_NoLongerMarksItsCardAsStartingFromThatWorkspace()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AContinuationWaitingForTheKeptVolumesOfflinePool(w);

        await Remove(w, w.Pool);

        Assert.False(ContinuingCard(w, archived).TryGetProperty("continues", out _));
    }

    [Fact]
    public async Task RemovingThePoolWithTheKeptVolume_WhileTheContinuationWaitsForIt_StartsItOnAnotherPoolFromTheBranchAlone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AContinuationWaitingForTheKeptVolumesOfflinePool(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        await Remove(w, w.Pool);

        Assert.Null((await pool02.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }

    /// <summary>The continuing thread's starting card.</summary>
    static System.Text.Json.JsonElement ContinuingCard(TeamAgentWorld w, SandboxSpec archived) =>
        w.Card(w.App.Sql().ExecuteScalar<long>("SELECT s.post_id FROM sandboxes s JOIN threads t ON t.root_id=s.thread_id WHERE t.continues=@t", new { t = archived.ThreadId }));

    /// <summary>The waiting line on the continuing thread's starting card.</summary>
    static string WaitingLine(TeamAgentWorld w, SandboxSpec archived)
    {
        var post = w.App.Sql().ExecuteScalar<long>("SELECT s.post_id FROM sandboxes s JOIN threads t ON t.root_id=s.thread_id WHERE t.continues=@t", new { t = archived.ThreadId });
        return w.Card(post).GetProperty("waiting").GetString()!;
    }
}
