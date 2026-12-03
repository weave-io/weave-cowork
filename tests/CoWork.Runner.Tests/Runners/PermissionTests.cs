using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A harness's permission request goes to whoever answers for the agent (through the sink), and the answer goes back to the harness.</summary>
public class PermissionTests
{
    static DeliverMessage AMessageThatNeedsPermission(long thread) =>
        new(1, thread, 1, "reviewer", "Be brief.", FakeHarness.Command(), Path.GetTempPath(), "PERMISSION please");

    [Fact]
    public async Task Deliver_WhenTheHarnessAsksPermission_AsksTheSinkWithTheToolAndItsOptions()
    {
        var sink = new RecordingSink { Answer = "allow" };
        await using var adapter = new AcpAdapter(sink);

        await adapter.Deliver(AMessageThatNeedsPermission(3));
        var asked = await sink.PermissionAsked();

        Assert.Equal(("Run ls", 2), (asked.Title, asked.Options.Length));
    }

    [Fact]
    public async Task Deliver_WhenThePermissionIsAllowed_SendsTheChosenOptionBackToTheHarness()
    {
        var sink = new RecordingSink { Answer = "allow" };
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessageThatNeedsPermission(3));

        Assert.Contains(sink.Events, e => e.Kind == StreamKinds.Text && e.Text!.Contains("\"selected\"") && e.Text.Contains("\"allow\""));
    }

    [Fact]
    public async Task Deliver_WhenThePermissionIsDenied_TellsTheHarnessItWasCancelled()
    {
        var sink = new RecordingSink { Answer = null };
        await using var adapter = new AcpAdapter(sink);

        await sink.Turn(adapter, AMessageThatNeedsPermission(4));

        Assert.Contains(sink.Events, e => e.Kind == StreamKinds.Text && e.Text!.Contains("cancelled"));
    }
}
