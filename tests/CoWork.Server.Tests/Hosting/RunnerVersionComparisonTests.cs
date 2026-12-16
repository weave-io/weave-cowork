using CoWork.Contracts;

namespace CoWork.Server.Tests.Hosting;

/// <summary>How a runner's build stands beside the server's (by the commit's date), what an older one can't do, and the header a runner sends
/// its version in (ideas/version-and-updates, decision 7).</summary>
public class RunnerVersionComparisonTests
{
    const string ServerCommit = "4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e";
    const string OtherCommit = "1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13";
    static readonly BuildVersion Server = new(ServerCommit, new DateTimeOffset(2026, 12, 14, 18, 41, 5, TimeSpan.Zero));
    static readonly long TheSecondOfDecember = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    static readonly long TheFifteenthOfDecember = new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    [Fact]
    public void Compare_TheServersOwnCommit_IsTheSame() =>
        Assert.Equal("same", RunnerVersions.Compare(Server, ServerCommit, Server.Date!.Value.ToUnixTimeMilliseconds()));

    [Fact]
    public void Compare_ACommitFromBeforeTheServers_IsOlder() =>
        Assert.Equal("older", RunnerVersions.Compare(Server, OtherCommit, TheSecondOfDecember));

    [Fact]
    public void Compare_ACommitFromAfterTheServers_IsNewer() =>
        Assert.Equal("newer", RunnerVersions.Compare(Server, OtherCommit, TheFifteenthOfDecember));

    [Fact]
    public void Compare_AnotherCommitWithoutADate_IsDifferent() =>
        Assert.Equal("different", RunnerVersions.Compare(Server, OtherCommit, null));

    [Fact]
    public void Compare_NoCommit_DoesntSayItsVersion() =>
        Assert.Equal("unsaid", RunnerVersions.Compare(Server, null, null));

    [Fact]
    public void Compare_WithAServerThatKnowsNoVersion_CantSay() =>
        Assert.Null(RunnerVersions.Compare(new BuildVersion(null, null), OtherCommit, TheSecondOfDecember));

    [Fact]
    public void Stops_ARunnerThatAnswersTheWorkspaceViewBeforePreviewsActions_StopsPreviewsActions() =>
        Assert.Equal("Preview’s actions need a newer runner.", RunnerVersions.Stops(2));

    [Fact]
    public void Stops_ARunnerFromBeforeEndThread_StopsRemovingArchivedThreadsWorktrees() =>
        Assert.Equal("Removing archived threads’ worktrees needs a newer runner.", RunnerVersions.Stops(3));

    [Fact]
    public void Stops_ASandboxsRunnerFromBeforeEndThread_StopsNothing_ForASandboxIsNeverSentIt() =>
        Assert.Null(RunnerVersions.Stops(3, inSandbox: true));

    [Fact]
    public void Stops_ARunnerThatAnswersOnlyChanges_StopsThePreviewCanvas() =>
        Assert.Equal("The Preview canvas needs a newer runner.", RunnerVersions.Stops(1));

    [Fact]
    public void Stops_ARunnerThatAnswersTheServersWorkspaceView_StopsNothing() =>
        Assert.Null(RunnerVersions.Stops(WorkspaceView.Version));

    [Fact]
    public void Stops_ARunnerThatDoesntSayItsWorkspaceView_IsNotGuessed() =>
        Assert.Null(RunnerVersions.Stops(null));

    [Fact]
    public void Header_ReadBack_IsTheVersionItWasMadeFrom()
    {
        var said = new RunnerVersion(OtherCommit, new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), 3);

        var read = RunnerVersion.FromHeader(said.ToHeader());

        Assert.Equal(said, read);
    }

    [Fact]
    public void Header_WithPartsThisServerDoesntKnow_IsStillRead() =>
        Assert.Equal(OtherCommit, RunnerVersion.FromHeader($"commit={OtherCommit}; harness=opencode 2.4.1")!.Commit);

    [Fact]
    public void Header_ThatNamesNoCommit_SaysNoVersion() =>
        Assert.Null(RunnerVersion.FromHeader("commit=not-a-commit; date=2026-12-02T10:00:00Z"));

    [Fact]
    public void Header_Missing_SaysNoVersion() =>
        Assert.Null(RunnerVersion.FromHeader(""));
}
