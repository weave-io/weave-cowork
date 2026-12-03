using System.Net;
using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// An idle sandbox is suspended: the server's idle clock asks the pool to stop it once no message is queued and no turn is open, the runner's
/// connection closes, and the volume stays for the next message.
/// </summary>
public class SuspendTests
{
    /// <summary>The idle time is 5 s (the shortest allowed) and Rosa's sandbox has answered: the idle clock is running.</summary>
    static async Task<SandboxSpec> AnIdleSandbox(TeamAgentWorld w)
    {
        (await w.Alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { idleSeconds = 5 })).EnsureSuccessStatusCode();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) { await box.Say("roundTax rounds to cents."); await box.End(); }
        return spec;
    }

    [Fact]
    public async Task IdleSetting_ByAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PutAsJsonAsync("/api/settings/sandboxes", new { idleSeconds = 5 });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task IdleClock_WhenTheSandboxIsIdle_AsksThePoolToSuspendIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await AnIdleSandbox(w);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<SuspendSandbox>(seconds: 30)).SandboxId);
    }

    [Fact]
    public async Task IdleClock_WhenTheSandboxIsIdle_RecordsTheIdleTimeItWaited()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AnIdleSandbox(w);

        await w.Pool.Next<SuspendSandbox>(seconds: 30);

        Assert.Equal(5, w.Count("SELECT json_extract(data,'$.idleSeconds') FROM events WHERE type='SandboxSuspending'"));
    }

    [Fact]
    public async Task Suspend_AsksThePoolToSuspendTheSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;

        var suspend = await w.AskToSuspend(spec);

        Assert.Equal(spec.SandboxId, suspend.SandboxId);
    }

    [Fact]
    public async Task Suspend_ClosesTheSandboxRunnersConnection()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;

        await w.AskToSuspend(spec);

        await box.Closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task SuspendedReport_MarksTheSandboxSuspended()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) await box.End();
        var suspend = await w.AskToSuspend(spec);

        await w.Pool.Report(suspend.SandboxId, SandboxStates.Suspended);

        Assert.Equal("suspended", w.Scalar<string>("SELECT state FROM sandboxes"));
    }

    [Fact]
    public async Task SuspendedReport_RecordsSuspendingThenSuspended()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box) await box.End();
        var suspend = await w.AskToSuspend(spec);

        await w.Pool.Report(suspend.SandboxId, SandboxStates.Suspended);

        Assert.Equal(new[] { "SandboxSuspending", "SandboxSuspended" }, w.App.Sql().Query<string>("SELECT type FROM events WHERE type LIKE 'SandboxSuspend%' ORDER BY position"));
    }
}
