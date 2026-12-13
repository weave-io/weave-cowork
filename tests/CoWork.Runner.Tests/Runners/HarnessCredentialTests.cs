using CoWork.Runner;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A personal agent's harness gets CoWork's tools for the thread it works in, never the runner's own token: that token opens the runner
/// hub, where whoever connects as the agent gets all of its threads, and it never expires.</summary>
public class HarnessCredentialTests
{
    const string RunnerToken = "runner-token-of-reviewer";

    [Fact]
    public async Task APersonalAgentsHarnessSession_IsNotGivenTheRunnersToken()
    {
        await using var link = new ServerLink(new SavedAgent("http://lumen.example", 7, "reviewer", RunnerToken), "laptop");

        var given = link.Adapter.McpServers("a harness", 42).ToJsonString();

        Assert.DoesNotContain(RunnerToken, given);
    }

    [Fact]
    public async Task APersonalAgentsHarnessSession_ReachesCoworksToolsOnThisMachine()
    {
        await using var link = new ServerLink(new SavedAgent("http://lumen.example", 7, "reviewer", RunnerToken), "laptop");

        Assert.StartsWith("http://127.0.0.1:", link.Adapter.Mcp!.Url);
    }

    [Fact]
    public async Task ASandboxsHarnessSession_ReachesCoworksToolsWithTheCredentialThePoolReplaces()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cowork-cred-{Guid.NewGuid():N}");
        try
        {
            await using var link = new ServerLink(new SavedAgent("http://127.0.0.1:3129", 7, "reviewer", SandboxCredentials.From(null).Token), "sandbox", sandboxWorkspace: dir);

            Assert.Equal(ServerForwarder.SandboxCredential, link.Adapter.Mcp!.CredentialFor(42));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
