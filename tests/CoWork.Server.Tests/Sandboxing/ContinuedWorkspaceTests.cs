using System.Net.Http.Json;
using CoWork.Contracts;
using static CoWork.Server.Tests.Sandboxing.ArchivedWorkspaceTests;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A thread that continues an archived one (Continue in a new thread) works on its branch in a new sandbox. When the archived thread's
/// volume was kept for its changes, that branch may exist only there (its commits were never pushed), so the new sandbox starts from it: the
/// pool is told which sandbox's kept volume has the branch, and a sandbox that continues one waits for the pool that has it while that pool is
/// online. Without it (the volume was deleted, or its pool is away) the branch starts as before: from the repository's, or the project's branch.</summary>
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
    public async Task Continue_WhileThePoolWithTheKeptVolumeIsOffline_StartsTheNewSandboxOnAnotherPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var archived = await AVolumeKeptForItsChanges(w);
        await using var other = await FakePool.Enrol(w.App, w.Alex);
        await w.Pool.GoOffline();

        await SamContinues(w, archived);

        Assert.Null((await other.Next<CreateSandbox>()).Spec.Workspace.ContinuesFrom);
    }
}
