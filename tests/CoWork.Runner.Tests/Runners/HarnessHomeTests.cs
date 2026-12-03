using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A project's harness gets data and state folders of its own; the sign-in is shared into them from the runner's own data folder.</summary>
public class HarnessHomeTests : IDisposable
{
    readonly RunnerOnAMachine _machine = new();
    public void Dispose() => _machine.Dispose();

    /// <summary>The runner's own data folder, signed in to GitHub Copilot through OpenCode.</summary>
    string ADataFolderSignedIn()
    {
        var own = Path.Combine(_machine.Dir, "own-data"); Directory.CreateDirectory(Path.Combine(own, "opencode"));
        File.WriteAllText(Path.Combine(own, "opencode", "auth.json"), "{\"github-copilot\":{\"type\":\"oauth\"}}");
        return own;
    }

    [Fact]
    public void For_TwoProjects_GivesEachItsOwnDataAndStateFolders()
    {
        var own = ADataFolderSignedIn();

        var a = HarnessHome.For(_machine.AgentRoot, 7, ownDataHome: own); var b = HarnessHome.For(_machine.AgentRoot, 8, ownDataHome: own);

        Assert.NotEqual(a["XDG_DATA_HOME"], b["XDG_DATA_HOME"]);
        Assert.NotEqual(a["XDG_STATE_HOME"], b["XDG_STATE_HOME"]);
    }

    [Fact]
    public void For_AProject_LeavesTheHomeAndConfigFoldersAlone()
    {
        var home = HarnessHome.For(_machine.AgentRoot, 7, ownDataHome: ADataFolderSignedIn());

        Assert.False(home.ContainsKey("HOME"));
        Assert.False(home.ContainsKey("XDG_CONFIG_HOME"));
    }

    [Fact]
    public void For_AProject_LinksTheSignInFromTheRunnersOwnDataFolder()
    {
        var own = ADataFolderSignedIn();

        var home = HarnessHome.For(_machine.AgentRoot, 7, ownDataHome: own);

        var linked = new FileInfo(Path.Combine(home["XDG_DATA_HOME"], "opencode", "auth.json"));
        Assert.Equal(Path.Combine(own, "opencode", "auth.json"), linked.LinkTarget);
        Assert.Contains("github-copilot", File.ReadAllText(linked.FullName));
    }

    [Fact]
    public void For_TheSameProjectAgain_GivesTheSameFoldersWithoutAnError()
    {
        var own = ADataFolderSignedIn();
        var first = HarnessHome.For(_machine.AgentRoot, 7, ownDataHome: own);

        var again = HarnessHome.For(_machine.AgentRoot, 7, ownDataHome: own);

        Assert.Equal(first, again);
    }
}
