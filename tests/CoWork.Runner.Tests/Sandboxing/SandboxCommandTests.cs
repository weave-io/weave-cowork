using CoWork.Contracts;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>What the pool reads from a create command: the container's name and the hosts on the sandbox's network list.</summary>
public class SandboxCommandTests
{
    [Fact]
    public void ContainerName_IsCoworkThePoolsKeyAndTheSandbox()
    {
        Assert.Equal("cowork-ab12cd34-p1-sb-7", PoolLink.ContainerName("ab12cd34-p1", "sb-7"));
    }

    [Fact]
    public void Hosts_AreTheNetworkListWithoutCoworksOwnAndWithoutRepeats()
    {
        var spec = new SandboxSpec("sb-7", 42, 7, "researcher", 9, new SandboxTemplate("img", new[] { "opencode", "acp" }, "m"), new SandboxWorkspace("none", null, null, null, "cowork/x"),
            new SandboxLimits(1500), new EgressPolicy(new[] { new EgressRule(new[] { "cowork-server", "cowork-gateway" }), new EgressRule(new[] { "github.com", "*.npmjs.org", "GitHub.com" }) }), "t");

        var hosts = PoolLink.Hosts(spec);

        Assert.Equal(new[] { "github.com", "*.npmjs.org" }, hosts);
    }
}
