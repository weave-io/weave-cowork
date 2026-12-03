using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The agents a runner has enrolled for, kept in a private file.</summary>
public class RunnerConfigTests
{
    static string AConfigPath() => Path.Combine(Path.GetTempPath(), $"cw-{Guid.NewGuid():N}", "agents.json");
    static SavedAgent TheReviewerWith(string token) => new("http://localhost:5880", 3, "reviewer", token);

    [Fact]
    public void Add_TheSameAgentEnrolledAgain_ReplacesItsToken()
    {
        var cfg = new RunnerConfig(AConfigPath());
        cfg.Add(TheReviewerWith("tok"));

        cfg.Add(TheReviewerWith("tok2"));     // re-enrolling replaces

        Assert.Equal("tok2", Assert.Single(cfg.Load()).Token);
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void Add_AnAgent_LeavesTheFileReadableAndWritableByItsOwnerOnly()
    {
        var path = AConfigPath();
        var cfg = new RunnerConfig(path);

        cfg.Add(TheReviewerWith("tok"));

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    [Fact]
    public void Remove_TheOnlySavedAgent_LeavesNone()
    {
        var cfg = new RunnerConfig(AConfigPath());
        cfg.Add(TheReviewerWith("tok"));

        cfg.Remove(cfg.Load()[0]);

        Assert.Empty(cfg.Load());
    }
}
