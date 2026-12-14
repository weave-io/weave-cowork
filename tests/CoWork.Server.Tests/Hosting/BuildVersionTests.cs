using CoWork.Contracts;

namespace CoWork.Server.Tests.Hosting;

/// <summary>Which version a build is: the commit and its date stamped at build time (src/Directory.Build.targets), or the commit the SDK put in
/// the informational version when nothing else was stamped.</summary>
public class BuildVersionTests
{
    const string Commit = "4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e";

    static Dictionary<string, string?> Stamped(string? commit, string? date) => new() { ["CoWorkCommit"] = commit, ["CoWorkCommitDate"] = date };
    static readonly Dictionary<string, string?> NothingStamped = new();

    [Fact]
    public void From_ABuildStampedWithItsCommitAndDate_IsThatCommitOfThatDate()
    {
        var v = BuildVersion.From(Stamped(Commit, "2026-12-14T19:41:05+01:00"), "1.0.0+" + Commit);

        Assert.Equal(new BuildVersion(Commit, new DateTimeOffset(2026, 12, 14, 19, 41, 5, TimeSpan.FromHours(1))), v);
    }

    [Fact]
    public void From_ABuildWithNothingStamped_TakesTheCommitFromTheInformationalVersion_WithoutADate()
    {
        var v = BuildVersion.From(NothingStamped, "1.0.0+" + Commit);

        Assert.Equal(new BuildVersion(Commit, null), v);
    }

    [Fact]
    public void From_ABuildThatKnewNoCommit_HasNeitherCommitNorDate()
    {
        var v = BuildVersion.From(Stamped("", "2026-12-14T19:41:05+01:00"), "1.0.0");

        Assert.Equal(new BuildVersion(null, null), v);
    }

    [Fact]
    public void From_AStampThatIsNoCommitId_IsIgnored()
    {
        var v = BuildVersion.From(Stamped("main; rm -rf /", null), "1.0.0");

        Assert.Null(v.Commit);
    }

    [Fact]
    public void ShortCommit_IsTheFirstSevenCharactersOfTheCommit()
    {
        var v = new BuildVersion(Commit, null);

        Assert.Equal("4f2c9e1", v.ShortCommit);
    }
}
