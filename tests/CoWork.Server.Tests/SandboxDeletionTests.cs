using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>
/// Sandboxing: a done thread's stopped sandbox is deleted after the retention time. While it is `deleting` the server waits for the pool to say
/// deleted or kept; a pool that restarts meanwhile is asked again, and a reply that came in meanwhile goes in once the pool has answered.
/// </summary>
public class SandboxDeletionTests
{
    /// <summary>Rosa asks the researcher something, it resolves the thread, and its sandbox is stopped (suspended, volume kept).</summary>
    static async Task<SandboxSpec> ADoneThreadWithAStoppedSandbox(SandboxTests.World w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "@researcher look at the cart")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using (var box = await FakeSandbox.Connect(w.App, create.Spec))
        {
            await box.NextDelivery();
            await Resolve(w, create.Spec.ThreadToken, "The cart rounds per line.");
            await box.End();
            await Until(() => w.App.Sql().ExecuteScalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@thread", new { thread }) is not null
                && w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@thread", new { thread }) == 0, "done");
        }
        await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 0);
        await w.Pool.Report((await w.Pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
        await Until(() => StateOf(w, create.Spec.SandboxId) == "suspended", "suspended");
        return create.Spec;
    }

    /// <summary>The agent calls cowork_resolve_thread from inside its sandbox.</summary>
    static async Task Resolve(SandboxTests.World w, string threadToken, string summary)
    {
        var http = w.App.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", threadToken);
        (await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "cowork_resolve_thread", arguments = new { summary } } }))
            .EnsureSuccessStatusCode();
    }

    /// <summary>The retention time has passed: the server asks the pool to delete the sandbox, which is now `deleting`.</summary>
    static async Task<DeleteSandbox> RetentionPassed(SandboxTests.World w)
    {
        await w.App.Services.GetRequiredService<Sandboxes>().Retire(retentionSeconds: 0);
        return await w.Pool.Next<DeleteSandbox>();
    }

    static string? StateOf(SandboxTests.World w, string sandboxId) =>
        w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(sandboxId) });

    static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done()) { if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException("timed out waiting for " + what); await Task.Delay(25); }
    }

    [Fact]
    public async Task PoolHello_WhenASandboxIsStillDeleting_AsksThePoolToDeleteItAgain()
    {
        await using var w = await SandboxTests.Setup();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        await RetentionPassed(w);

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();

        var again = await w.Pool.Next<DeleteSandbox>();
        Assert.Equal((spec.SandboxId, true, "cowork-sandbox-opencode:2.4.1", "main"), (again.SandboxId, again.KeepIfChanged, again.Image, again.BaseBranch));
    }

    [Fact]
    public async Task DeletedReport_WhenAReplyCameInWhileDeleting_StartsAFreshSandbox()
    {
        await using var w = await SandboxTests.Setup();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        var delete = await RetentionPassed(w);
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task DeletedReport_WhenTheSandboxIsStartingAgain_LeavesItStarting()
    {
        await using var w = await SandboxTests.Setup();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        var delete = await RetentionPassed(w);
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);
        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);
        await w.Pool.Next<CreateSandbox>();

        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);          // the same delete answered twice: a pool that reconnected was asked again

        Assert.Equal("starting", StateOf(w, spec.SandboxId));
    }

    [Fact]
    public async Task KeptReport_WhenAReplyCameInWhileDeleting_ResumesTheSandbox()
    {
        await using var w = await SandboxTests.Setup();
        var spec = await ADoneThreadWithAStoppedSandbox(w);
        var delete = await RetentionPassed(w);
        await w.Rosa.Post(w.Channel, "@researcher one more thing", spec.ThreadId);

        await w.Pool.Report(delete.SandboxId, SandboxStates.Kept, "cowork/look-at-the-cart-3 has 1 commit not on main, so its volume is kept");

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }
}
