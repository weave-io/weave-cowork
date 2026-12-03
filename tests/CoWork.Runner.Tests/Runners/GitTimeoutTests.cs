using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>What a workspace's git command says when it runs out of time.</summary>
public class GitTimeoutTests
{
    [Fact]
    public void TookTooLong_HalfAMinute_SaysHowLongInMinutes()
    {
        var said = Workspaces.TookTooLong("config", TimeSpan.FromSeconds(30));

        Assert.Equal("git config took longer than 0.5 minutes.", said);
    }

    [Fact]
    public void TookTooLong_OnAMachineWithADecimalComma_StillSaysTheMinutesWithAPoint()
    {
        using var german = MachineCulture.German();

        var said = Workspaces.TookTooLong("config", TimeSpan.FromSeconds(30));

        Assert.Equal("git config took longer than 0.5 minutes.", said);
    }
}
