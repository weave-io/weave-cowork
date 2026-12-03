using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.FakeHarness;
using static CoWork.Runner.Tests.Support.RunnerOnAMachine;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The adapter runs one harness process per agent and project, each keeping its data in the project's own folder.</summary>
public class HarnessProcessTests : IDisposable
{
    readonly RunnerOnAMachine _machine = new();
    public void Dispose() => _machine.Dispose();

    [Fact]
    public async Task ThreadsInOneProject_ShareOneHarnessProcess()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);

        await Task.WhenAll(
            sink.Turn(adapter, AMessage(11, "WHERE", 7, OnTheRepository(bare, "cowork/rounding-11"))),
            sink.Turn(adapter, AMessage(12, "WHERE", 7, OnTheRepository(bare, "cowork/cart-12"))));

        Assert.Equal(Field(sink.Said(11), "pid"), Field(sink.Said(12), "pid"));
    }

    [Fact]
    public async Task ThreadsInDifferentProjects_GetDifferentHarnessProcesses()
    {
        var folder = _machine.AGitFolder();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);

        await sink.Turn(adapter, AMessage(1, "WHERE", 7, OnTheFolder(folder, "cowork/specs-1")));
        await sink.Turn(adapter, AMessage(3, "WHERE", 8, OnNoWorkspace("cowork/talk-3")));

        Assert.NotEqual(Field(sink.Said(1), "pid"), Field(sink.Said(3), "pid"));
    }

    [Theory]
    [InlineData(7L, "7")]
    [InlineData(8L, "8")]
    public async Task AProjectsHarness_KeepsItsDataInTheProjectsOwnFolder(long project, string folder)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);

        await sink.Turn(adapter, AMessage(3, "WHERE", project, OnNoWorkspace("cowork/talk-3")));

        Assert.Equal(Path.Combine(_machine.AgentRoot, "projects", folder, "harness", "data"), Field(sink.Said(3), "data"));
    }
}
