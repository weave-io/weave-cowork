using System.Text.Json.Nodes;
using CoWork.Contracts;
using CoWork.Runner;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A sandbox's harness session gets the project's outside tools beside CoWork's own: each an MCP server of its own on the server's tool
/// gateway, reached through the pool's server.sock with the credential the pool replaces, so no tool's token is ever in the sandbox. (A harness
/// not started yet takes them through the stdio bridge; one that says it takes MCP over HTTP gets the same addresses and headers.)</summary>
public class OutsideToolsTests
{
    static async Task<JsonArray> ServersFor(Action<ServerLink> arrange)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"cowork-tools-{Guid.NewGuid():N}");
        try
        {
            await using var link = new ServerLink(new SavedAgent("http://127.0.0.1:3129", 7, "builder", SandboxCredentials.From(null).Token), "sandbox", sandboxWorkspace: dir);
            arrange(link);
            return link.Adapter.McpServers("agent", 42);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task McpServers_ForAThreadWhoseProjectHasLinear_ListsItBesideCoworksTools()
    {
        var servers = await ServersFor(l => l.Adapter.GiveTools(42, [new ToolServer("linear", "/connections/3/mcp")]));

        Assert.Equal(["cowork", "linear"], servers.Select(s => (string?)s!["name"]));
    }

    [Fact]
    public async Task McpServers_ForAnOutsideTool_GoesToTheServersToolGatewayThroughTheLoopback()
    {
        var servers = await ServersFor(l => l.Adapter.GiveTools(42, [new ToolServer("linear", "/connections/3/mcp")]));

        Assert.Equal("http://127.0.0.1:3129/connections/3/mcp", (string?)servers[1]!["args"]!.AsArray().Last());
    }

    [Fact]
    public async Task McpServers_ForAnOutsideTool_CarriesOnlyTheCredentialThePoolReplaces()
    {
        var servers = await ServersFor(l => l.Adapter.GiveTools(42, [new ToolServer("linear", "/connections/3/mcp")]));

        Assert.Equal(ServerForwarder.SandboxCredential, (string?)servers[1]!["env"]![0]!["value"]);
    }

    [Fact]
    public async Task McpServers_ForAThreadWithNoOutsideTools_ListsOnlyCoworksTools()
    {
        var servers = await ServersFor(_ => { });

        Assert.Equal(["cowork"], servers.Select(s => (string?)s!["name"]));
    }

    [Fact]
    public async Task McpServers_ForAToolNamedLikeCoworksOwn_LeavesItOut()
    {
        var servers = await ServersFor(l => l.Adapter.GiveTools(42, [new ToolServer("cowork", "/connections/3/mcp")]));

        Assert.Equal(["cowork"], servers.Select(s => (string?)s!["name"]));
    }
}
