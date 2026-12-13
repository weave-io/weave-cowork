using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.FakeHarness;
using static CoWork.Runner.Tests.Support.RunnerOnAMachine;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A harness can exit by itself (it crashes, or quits), and the next message starts it again. What the old harness started
/// (a dev server in the workspace) is ended then, as if the runner had stopped it, and never outlives the runner.</summary>
public class HarnessThatExitsByItselfTests : IDisposable
{
    const long Project = 7;
    readonly RunnerOnAMachine _machine = new();
    readonly ProgramTheAgentStarted _program = new();
    public void Dispose() { _program.Dispose(); _machine.Dispose(); }

    [LinuxFact]
    public async Task DisposingTheAdapter_AfterTheHarnessWasStartedAgain_EndsTheProgramTheOldHarnessStarted()
    {
        var sink = new RecordingSink();
        var adapter = _machine.AnAdapter(sink);
        await AHarnessThatStartedTheProgramAndCrashed(adapter, sink, thread: 1);
        await sink.Turn(adapter, InTheProject(1, "ECHO again"));

        await adapter.DisposeAsync();

        Assert.True(await _program.Ends());
    }

    [LinuxFact]
    public async Task StartingTheHarnessAgain_EndsTheProgramTheOldHarnessStarted()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await AHarnessThatStartedTheProgramAndCrashed(adapter, sink, thread: 1);

        await sink.Turn(adapter, InTheProject(1, "ECHO again"));

        Assert.False(_program.IsRunning);
    }

    [LinuxFact]
    public async Task StartingTheHarnessAgain_AnswersTheMessage()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await AHarnessThatStartedTheProgramAndCrashed(adapter, sink, thread: 1);

        await sink.Turn(adapter, InTheProject(1, "ECHO again"));

        Assert.StartsWith("ECHO[", sink.LastSaid(1));
    }

    [LinuxFact]
    public async Task TwoThreadsMessagingTheCrashedHarnessAtOnce_ShareOneNewHarness()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await AHarnessThatStartedTheProgramAndCrashed(adapter, sink, thread: 1);

        await Task.WhenAll(sink.Turn(adapter, InTheProject(1, "WHERE")), sink.Turn(adapter, InTheProject(2, "WHERE")));

        Assert.Equal(Field(sink.LastSaid(1), "pid"), Field(sink.LastSaid(2), "pid"));
    }

    [LinuxFact]
    public async Task AMessage_WhileTheHarnessRuns_LeavesTheProgramItStartedRunning()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, InTheProject(1, _program.Prompt));

        await sink.Turn(adapter, InTheProject(1, "ECHO again"));

        Assert.True(_program.IsRunning);
    }

    /// <summary>The project's harness starts the program, then exits by itself in the middle of the next turn.</summary>
    async Task AHarnessThatStartedTheProgramAndCrashed(Acp.AcpAdapter adapter, RecordingSink sink, long thread)
    {
        await sink.Turn(adapter, InTheProject(thread, _program.Prompt + " WHERE"));
        var harness = Field(sink.LastSaid(thread), "pid");
        await sink.Turn(adapter, InTheProject(thread, "QUIT"));
        Assert.True(await ProgramTheAgentStarted.HarnessHasExited(harness));
        Assert.True(_program.IsRunning);
    }

    static CoWork.Contracts.DeliverMessage InTheProject(long thread, string text) => AMessage(thread, text, Project, OnNoWorkspace($"cowork/talk-{thread}"));
}
