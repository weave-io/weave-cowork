using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Sandboxing: an archived thread's stopped sandbox is deleted. While it is `deleting` the server waits for the pool to say deleted or kept; a
/// pool that restarts meanwhile is asked again. A done thread whose delete the old 7-day retention asked for (before thread archive) still takes
/// replies, and a reply that came in meanwhile goes in once the pool has answered.
/// </summary>
public class SandboxDeletionTests
{
    /// <summary>Rosa asks the researcher something, it resolves the thread, and its sandbox is stopped (suspended, volume kept).</summary>
    static async Task<SandboxSpec> ADoneThreadWithAStoppedSandbox(TeamAgentWorld w)
    {
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using (box)
        {
            await McpCall.Tool(w.App, spec.ThreadToken, "cowork_resolve_thread", new { summary = "The cart rounds per line." });     // from inside its sandbox
            await box.End();
            await Wait.Until(() => w.Scalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@thread", new { thread }) is not null
                && w.Count("SELECT COUNT(*) FROM open_turns WHERE thread_id=@thread", new { thread }) == 0, "done");
        }
        await w.Suspended(spec);
        await Wait.Until(() => StateOf(w, spec.SandboxId) == "suspended", "suspended");
        return spec;
    }

    /// <summary>Rosa archives the thread: the server asks the pool to delete the sandbox, which is now `deleting`.</summary>
    static async Task<DeleteSandbox> Archived(TeamAgentWorld w, SandboxSpec spec)
    {
        (await w.Rosa.Http.PostAsync($"/api/threads/{spec.ThreadId}/archive", null)).EnsureSuccessStatusCode();
        return await w.Pool.Next<DeleteSandbox>(seconds: 30);
    }

    static string? StateOf(TeamAgentWorld w, string sandboxId) =>
        w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(sandboxId) });

    [Fact]
    public async Task PoolHello_WhenASandboxIsStillDeleting_AsksThePoolToDeleteItAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        await Archived(w, spec);

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();

        var again = await w.Pool.Next<DeleteSandbox>();
        Assert.Equal((spec.SandboxId, true, "cowork-sandbox-opencode:2.4.1", "main"), (again.SandboxId, again.KeepIfChanged, again.Image, again.BaseBranch));
    }

    [Fact]
    public async Task DeletedReport_WhenAReplyCameInWhileDeleting_StartsAFreshSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        await OldRetention.DeleteRequested(w, spec);
        var delete = spec;
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task DeletedReport_WhenTheSandboxIsStartingAgain_LeavesItStarting()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        await OldRetention.DeleteRequested(w, spec);
        var delete = spec;
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);
        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);
        await w.Pool.Next<CreateSandbox>();

        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);          // the same delete answered twice: a pool that reconnected was asked again

        Assert.Equal("starting", StateOf(w, spec.SandboxId));
    }

    [Fact]
    public async Task KeptReport_WhenAReplyCameInWhileDeleting_ResumesTheSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        await OldRetention.DeleteRequested(w, spec);
        var delete = spec;
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        await w.Pool.Report(delete.SandboxId, SandboxStates.Kept, "cowork/look-at-the-cart-3 has 1 commit not on main, so its volume is kept");

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }
}
