using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>
/// A pool process that starts again stops every container the earlier one left and says hello with nothing running. A sandbox the server
/// had asked it to start or resume must not be left `starting` for good: the pool is asked again, with a new thread token.
/// </summary>
public class PoolRestartTests
{
    static async Task<CreateSandbox> Ask(TeamAgentWorld w, string text)
    {
        await w.Rosa.Post(w.Channel, text);
        return await w.Pool.Next<CreateSandbox>();
    }

    static async Task<(long Thread, ResumeSandbox Resume)> AResumingSandbox(TeamAgentWorld w)
    {
        var create = await Ask(w, "@researcher read src/tax.ts");
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using (var box = await FakeSandbox.Connect(w.App, create.Spec)) { await box.NextDelivery(); await box.End(); }
        await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 0);
        await w.Pool.Report((await w.Pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
        await w.Rosa.Post(w.Channel, "@researcher and src/cart.ts?", create.Spec.ThreadId);
        return (create.Spec.ThreadId, await w.Pool.Next<ResumeSandbox>());
    }

    [Fact]
    public async Task Hello_AfterARestartWhileASandboxWasStarting_AsksThePoolToCreateItAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var create = await Ask(w, "@researcher hello");

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();

        Assert.Equal(create.Spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task Hello_AfterARestartWhileASandboxWasStarting_RevokesTheOldThreadTokenForANewOne()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var create = await Ask(w, "@researcher hello");

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();

        var again = await w.Pool.Next<CreateSandbox>();
        Assert.NotEqual(create.Spec.ThreadToken, again.Spec.ThreadToken);
        await Assert.ThrowsAnyAsync<Exception>(() => FakeSandbox.Connect(w.App, create.Spec));
    }

    [Fact]
    public async Task Hello_AfterARestartWhileASandboxWasResuming_AsksThePoolToResumeItAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, resume) = await AResumingSandbox(w);

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();

        Assert.Equal(resume.Spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task Hello_AfterARestartWhileASandboxWasStarting_TheQueuedMessageReachesTheSandboxStartedAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await Ask(w, "@researcher read src/tax.ts");

        await w.Pool.GoOffline();
        await w.Pool.ComeBack();
        var again = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(again.Spec.SandboxId, SandboxStates.Running);
        await using var box = await FakeSandbox.Connect(w.App, again.Spec);

        Assert.Contains("read src/tax.ts", (await box.NextDelivery()).Text);
    }

    [Fact]
    public async Task Hello_AfterARestartWhileASandboxRunsThere_DoesNotAskForItAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var create = await Ask(w, "@researcher hello");

        await w.Pool.GoOffline();
        await w.Pool.ComeBack(running: new[] { create.Spec.SandboxId });
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);

        Assert.Equal("running", w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes"));
        Assert.False(w.Pool.HasMore);
    }
}
