using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.HarnessThatStartsAServer;

namespace CoWork.Runner.Tests.Runners;

/// <summary>When the runner stops a harness (it stops, or its agent is disconnected), everything the harness started stops with it:
/// the harness runs in its own process group, and that group is the runner's to end, whether the harness has exited or not.</summary>
public class StoppingAHarnessTests
{
    [LinuxFact]
    public async Task Dispose_WhenTheHarnessExitsOnEndOfInput_EndsTheProgramItStarted()
    {
        using var harness = await ThatExitsOnEndOfInput();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
        Assert.False(harness.SomethingListensOnTheProgramsPort());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheProgramHasItsOwnStdio_EndsIt()
    {
        using var harness = await ThatExitsOnEndOfInput_WithADetachedProgram();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheHarnessIgnoresEndOfInput_EndsTheHarness()
    {
        using var harness = await ThatIgnoresEndOfInput();

        await harness.Process.DisposeAsync();

        Assert.False(harness.Process.IsRunning);
    }

    [LinuxFact]
    public async Task Dispose_WhenTheHarnessIgnoresEndOfInput_EndsTheProgramItStarted()
    {
        using var harness = await ThatIgnoresEndOfInput();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheProgramIgnoresSigterm_StillEndsIt()
    {
        using var harness = await WithAProgramThatIgnoresSigterm();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheProgramIsInASessionOfItsOwn_EndsIt()
    {
        using var harness = await ThatExitsOnEndOfInput_WithAProgramInItsOwnSession();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
        Assert.False(harness.SomethingListensOnTheProgramsPort());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheHarnessIgnoresEndOfInput_EndsTheProgramInASessionOfItsOwn()
    {
        using var harness = await ThatIgnoresEndOfInput_WithAProgramInItsOwnSession();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
    }

    [LinuxFact]
    public async Task Dispose_WhenTheProgramDaemonisedItself_EndsIt()
    {
        using var harness = await ThatExitsOnEndOfInput_WithADaemonisedProgram();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
    }

    [LinuxFact]
    public async Task Dispose_LeavesAProgramTheHarnessDidNotStartRunning()
    {
        using var bystander = Bystander.Start();
        using var harness = await ThatExitsOnEndOfInput_WithAProgramInItsOwnSession();

        await harness.Process.DisposeAsync();

        Assert.True(await harness.ProgramEnds());
        Assert.True(bystander.IsRunning);
    }
}
