using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Stop a done thread's sandbox (Sandboxing, ideas/thread-lifecycle, slice 1 of docs/build/thread-archive.md): once a thread is resolved and its
/// agent's turn has ended, its sandbox is suspended at once with the reason "done", instead of after the idle time. The pool has the slot back,
/// the volume stays, and the thread says so.
/// </summary>
public class StopOnDoneTests
{
    /// <summary>Rosa's thread with the researcher, its sandbox running and its turn open.</summary>
    static Task<(long Thread, SandboxSpec Spec, FakeSandbox Box)> RosasThreadInATurn(TeamAgentWorld w) => w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");

    /// <summary>The researcher calls cowork_resolve_thread from inside its sandbox and the thread is done.</summary>
    static async Task Resolve(TeamAgentWorld w, SandboxSpec spec)
    {
        var (_, error) = await McpCall.Tool(w.App, spec.ThreadToken, "cowork_resolve_thread", new { summary = "Done: tax rounds to cents" });
        Assert.False(error);
        await Wait.Until(() => w.Scalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@t", new { t = spec.ThreadId }) is not null, "the thread to be done");
    }

    /// <summary>The researcher's turn ends and the server has seen it.</summary>
    static async Task EndTheTurn(TeamAgentWorld w, FakeSandbox box)
    {
        await box.End();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
    }

    /// <summary>Rosa's thread, resolved by the researcher, whose turn has ended: done, its sandbox still running.</summary>
    static async Task<SandboxSpec> ADoneThreadWithItsTurnEnded(TeamAgentWorld w)
    {
        var (_, spec, box) = await RosasThreadInATurn(w);
        await using (box) { await Resolve(w, spec); await EndTheTurn(w, box); }
        return spec;
    }

    /// <summary>The automation, run now (the server also runs it every second).</summary>
    static Task StopDone(TeamAgentWorld w) => w.App.Services.GetRequiredService<Sandboxes>().StopDone();

    static int Suspendings(TeamAgentWorld w) => w.Count("SELECT COUNT(*) FROM events WHERE type='SandboxSuspending'");

    static string StateOf(TeamAgentWorld w, SandboxSpec spec) => w.Scalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(spec.SandboxId) })!;

    [Fact]
    public async Task ADoneThread_OnceItsTurnHasEnded_HasItsSandboxSuspendedWithoutWaitingForTheIdleTime()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var spec = await ADoneThreadWithItsTurnEnded(w);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<SuspendSandbox>(seconds: 10)).SandboxId);
    }

    [Fact]
    public async Task StopDone_ADoneThreadWithItsTurnEnded_SuspendsItsSandboxForTheReasonDone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ADoneThreadWithItsTurnEnded(w);

        await StopDone(w);

        Assert.Equal("done", w.Scalar<string>("SELECT json_extract(data,'$.reason') FROM events WHERE type='SandboxSuspending'"));
    }

    [Fact]
    public async Task StopDone_WhileTheTurnThatResolvedTheThreadIsStillOpen_LeavesTheSandboxRunning()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await RosasThreadInATurn(w);
        await using var _ = box;
        await Resolve(w, spec);

        await StopDone(w);

        Assert.Equal(0, Suspendings(w));
    }

    [Fact]
    public async Task StopDone_AThreadThatIsNotDone_LeavesItsSandboxRunning()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await RosasThreadInATurn(w);
        await using (box) await EndTheTurn(w, box);

        await StopDone(w);

        Assert.Equal(0, Suspendings(w));
    }

    [Fact]
    public async Task SuspendedReport_ForADoneThread_MarksTheSandboxSuspendedWithItsVolumeKept()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsTurnEnded(w);
        var suspend = await w.Pool.Next<SuspendSandbox>(seconds: 10);

        await w.Pool.Report(suspend.SandboxId, SandboxStates.Suspended);

        await Wait.Until(() => StateOf(w, spec) == "suspended", "suspended");
    }

    [Fact]
    public async Task StopDone_ADoneThread_SaysInTheThreadThatTheAgentsSandboxStopped()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsTurnEnded(w);

        await StopDone(w);

        Assert.Equal("researcher’s sandbox stopped: the thread is done.",
            w.Scalar<string>("SELECT body FROM posts WHERE thread_id=@t AND kind='notice' AND json_extract(meta,'$.sandboxStopped')=1", new { t = spec.ThreadId }));
    }

    [Fact]
    public async Task StopDone_ADoneThread_TellsTheSandboxsCardWhyItStopped()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ADoneThreadWithItsTurnEnded(w);

        await StopDone(w);

        Assert.Equal("done", w.Card(w.Scalar<long>("SELECT id FROM posts WHERE kind='sandbox'")).GetProperty("why").GetString());
    }

    [Fact]
    public async Task StopDone_RunAgainAfterTheSandboxStopped_SaysItOnce()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ADoneThreadWithItsTurnEnded(w);
        await StopDone(w);

        await StopDone(w);

        Assert.Equal(1, Suspendings(w));
    }

    [Fact]
    public async Task Reply_ToADoneThreadWhoseSandboxStopped_ResumesTheSameSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var spec = await ADoneThreadWithItsTurnEnded(w);
        await w.Pool.Report((await w.Pool.Next<SuspendSandbox>(seconds: 10)).SandboxId, SandboxStates.Suspended);
        await Wait.Until(() => StateOf(w, spec) == "suspended", "suspended");

        await w.Rosa.Post(w.Channel, "@researcher does it round half up?", spec.ThreadId);

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }
}
