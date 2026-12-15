using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A 🛑 from whoever answers for the agent reaches the runner as StopTurn: the adapter cancels the thread's harness session (ACP
/// session/cancel), and the harness ends its turn.</summary>
public class StoppingATurnTests
{
    static DeliverMessage ALongTurn(long thread) => new(1, thread, 1, "reviewer", "Be brief.", FakeHarness.Command(), Path.GetTempPath(), "WAIT until stopped");

    [Fact]
    public async Task Stop_WhileTheHarnessWorks_CancelsItsSessionAndTheTurnEnds()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);
        var turn = adapter.Deliver(ALongTurn(5));
        await sink.Saw(5, "WORKING");

        await adapter.Stop(5);
        await turn; await sink.TurnEnded(5);

        Assert.EndsWith("STOPPED", sink.Said(5));
    }

    [Fact]
    public async Task Stop_OfAThreadThisRunnerHasNoSessionFor_DoesNothing()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        var stopped = await adapter.Stop(99);

        Assert.False(stopped);
    }
}
