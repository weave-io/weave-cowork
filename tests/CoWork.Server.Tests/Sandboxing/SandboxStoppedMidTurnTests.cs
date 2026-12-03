using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A sandbox that stops unexpectedly mid-turn is started again once, on its volume with the same message; if it stops again, the turn fails.
/// </summary>
public class SandboxStoppedMidTurnTests
{
    /// <summary>Rosa's sandbox is reading src/tax.ts (an answer streaming, a tool running) when its container stops: the runner's connection is
    /// gone and the pool reports it suspended.</summary>
    static async Task<(long Thread, SandboxSpec Spec)> ASandboxThatStoppedMidTurn(TeamAgentWorld w)
    {
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await box.Say("Reading…");
        await box.Conn.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolStart, null, "t1", "read src/tax.ts", "read", "running"));
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='tool'") == 1, "the tool row");
        await box.DisposeAsync();
        await w.Pool.Report(spec.SandboxId, SandboxStates.Suspended, "its container stopped");
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='notice'") == 1, "the notice");
        return (thread, spec);
    }

    /// <summary>The sandbox was started again after it stopped and its runner connected.</summary>
    static async Task<(long Thread, ResumeSandbox Resume, FakeSandbox Box)> ASandboxStartedAgain(TeamAgentWorld w)
    {
        var (thread, _) = await ASandboxThatStoppedMidTurn(w);
        var resume = await w.Pool.Next<ResumeSandbox>();
        return (thread, resume, await w.Start(resume.Spec));
    }

    /// <summary>The sandbox started again and got the message, then stopped a second time.</summary>
    static async Task<long> ASandboxThatStoppedTwice(TeamAgentWorld w)
    {
        var (thread, resume, box) = await ASandboxStartedAgain(w);
        await box.NextDelivery();
        await box.DisposeAsync();
        await w.Pool.Report(resume.Spec.SandboxId, SandboxStates.Suspended, "its container stopped");
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnFailed'") == 1, "the failure");
        return thread;
    }

    static string ExtractText(string wrapped) => wrapped[(wrapped.IndexOf('>') + 1)..wrapped.LastIndexOf("</cowork-message>", StringComparison.Ordinal)];

    [Fact]
    public async Task SuspendedReport_MidTurn_SaysItIsTryingAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ASandboxThatStoppedMidTurn(w);

        Assert.Equal("researcher's sandbox stopped unexpectedly. Trying again.", w.Scalar<string>("SELECT body FROM posts WHERE kind='notice'"));
    }

    [Fact]
    public async Task SuspendedReport_MidTurn_FailsTheToolCallThatWillNotFinish()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ASandboxThatStoppedMidTurn(w);

        Assert.Equal("failed", w.Scalar<string>("SELECT json_extract(meta,'$.status') FROM posts WHERE kind='tool'"));
    }

    [Fact]
    public async Task SuspendedReport_MidTurn_AsksThePoolToResumeTheSameSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, spec) = await ASandboxThatStoppedMidTurn(w);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);       // the same sandbox, its volume, a new token
    }

    [Fact]
    public async Task SandboxStartedAgain_GetsTheSameMessageAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ASandboxStartedAgain(w);
        await using var _ = box;

        var d = await box.NextDelivery();

        Assert.Equal("@researcher read src/tax.ts", ExtractText(d.Text));
    }

    [Fact]
    public async Task SandboxStartedAgain_DoesNotFailTheTurn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ASandboxStartedAgain(w);
        await using var _ = box;

        await box.NextDelivery();

        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM events WHERE type='TurnFailed'"));
    }

    [Fact]
    public async Task SandboxStartedAgain_HasClosedTheCutOffAnswer()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ASandboxStartedAgain(w);
        await using var _ = box;

        await box.NextDelivery();

        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM posts WHERE kind='text' AND streaming=1"));
    }

    [Fact]
    public async Task SuspendedReport_MidTurnASecondTime_FailsTheTurn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, resume, box) = await ASandboxStartedAgain(w);
        await box.NextDelivery();
        await box.DisposeAsync();

        await w.Pool.Report(resume.Spec.SandboxId, SandboxStates.Suspended, "its container stopped");

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnFailed'") == 1, "the failure");
    }

    [Fact]
    public async Task SuspendedReport_MidTurnASecondTime_SaysTheTurnEnded()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ASandboxThatStoppedTwice(w);

        Assert.Equal("researcher's sandbox stopped unexpectedly again, so this turn ended.", w.Scalar<string>("SELECT body FROM posts WHERE kind='notice' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task SuspendedReport_MidTurnASecondTime_LeavesNothingInLine()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var thread = await ASandboxThatStoppedTwice(w);

        Assert.Equal(0, w.QueuedIn(thread));
    }

    [Fact]
    public async Task SuspendedReport_MidTurnASecondTime_LeavesNoTurnOpen()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ASandboxThatStoppedTwice(w);

        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM open_turns"));
    }
}
