using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The adapter runs one harness session per thread: a message is a turn in it, and the agent's instructions open it.</summary>
public class HarnessSessionTests
{
    static DeliverMessage AMessage(long thread, string text) =>
        new(1, thread, 1, "reviewer", "Be brief.", FakeHarness.Command(), Path.GetTempPath(), text);

    [Fact]
    public async Task Deliver_AMessage_StreamsTextAndToolRowsThenEndsTheTurn()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessage(5, "hello"));

        Assert.Equal(new[] { StreamKinds.Text, StreamKinds.ToolStart, StreamKinds.ToolEnd, StreamKinds.Text, StreamKinds.TurnEnded }, sink.Events.Select(e => e.Kind));
    }

    [Fact]
    public async Task Deliver_AMessageThatClaudeCodeAnswersAfterReadingAFile_EndsTheReadsToolRow()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessage(6, "CLAUDE_READ"));

        Assert.Equal(new[] { StreamKinds.ToolStart, StreamKinds.ToolUpdate, StreamKinds.ToolEnd, StreamKinds.Text, StreamKinds.TurnEnded }, sink.Events.Select(e => e.Kind));
    }

    [Fact]
    public async Task Deliver_TheFirstMessageInAThread_OpensTheHarnessSessionWithTheInstructions()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessage(1, "ECHO one"));

        Assert.Contains("Be brief.", sink.Said(1, 0));
    }

    [Fact]
    public async Task Deliver_ALaterMessageInTheSameThread_LeavesTheInstructionsOut()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "ECHO one"));

        await sink.Turn(adapter, AMessage(1, "ECHO two"));

        Assert.DoesNotContain("Be brief.", sink.Said(1, 1));
    }

    [Fact]
    public async Task Deliver_TheFirstMessageInAnotherThread_OpensANewHarnessSessionWithTheInstructions()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "ECHO one"));
        await sink.Turn(adapter, AMessage(1, "ECHO two"));

        await sink.Turn(adapter, AMessage(2, "ECHO three"));

        Assert.Contains("Be brief.", sink.Said(2, 0));      // a new thread is a new harness session
    }

    [Fact]
    public async Task Deliver_WhenTheHarnessCannotStart_StreamsAnError()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessage(9, "hi") with { HarnessCommand = new[] { "definitely-not-a-real-command-xyz" } });

        Assert.Contains(sink.Events, e => e.Kind == StreamKinds.Error);
    }

    [Fact]
    public async Task Deliver_WhenTheHarnessCannotStart_EndsTheTurn()
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink);

        await adapter.Deliver(AMessage(9, "hi") with { HarnessCommand = new[] { "definitely-not-a-real-command-xyz" } });
        await sink.TurnEnded(9);

        Assert.Contains(sink.Events, e => e.Kind == StreamKinds.TurnEnded);
    }
}
