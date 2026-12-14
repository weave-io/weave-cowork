using CoWork.Runner;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>Inside a sandbox, git to the company's repository hosts is rewritten to CoWork's git proxy, so the harness's plain
/// <c>git clone https://github.com/…</c> goes through the server and holds no credential.</summary>
public class GitThroughCoWorkTests
{
    [Fact]
    public void Settings_ForAHost_SendItsHttpsAddressesToTheGitProxy() =>
        Assert.Equal(new[] { ("url.http://127.0.0.1:3129/git/github.com/.insteadOf", "https://github.com/") },
            GitThroughCoWork.Settings("http://127.0.0.1:3129/", ["github.com"]));

    [Fact]
    public void Settings_ForSomethingThatIsNotAHost_SayNothingAboutIt() =>
        Assert.Empty(GitThroughCoWork.Settings("http://127.0.0.1:3129", ["", "github.com/evil", "a b"]));
}
