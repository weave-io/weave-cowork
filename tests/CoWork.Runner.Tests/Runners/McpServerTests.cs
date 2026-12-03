using System.Text.Json;
using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>Every harness session gets CoWork's tools as an MCP server: over HTTP when the harness can take it, else through a stdio bridge
/// (this runner's own binary).</summary>
public class McpServerTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-mcp-{Guid.NewGuid():N}");
    public McpServerTests() { Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>The one MCP server the fake harness says its harness session was given.</summary>
    async Task<JsonElement> TheServerGivenTo(string[] harnessCommand)
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, null, Path.Combine(_dir, "runner")) { Mcp = new McpEndpoint("http://127.0.0.1:5884/mcp", "tok-123") };
        await sink.Turn(adapter, new DeliverMessage(1, 42, 7, "reviewer", "", harnessCommand, Path.Combine(_dir, "ws"), "MCPS"));
        return JsonDocument.Parse(sink.Said(42)).RootElement[0];
    }

    static Dictionary<string, string?> NamesAndValues(JsonElement list) =>
        list.EnumerateArray().ToDictionary(h => h.GetProperty("name").GetString()!, h => h.GetProperty("value").GetString());

    [Fact]
    public async Task Deliver_ToAHarnessThatTakesHttp_GivesItCoworksEndpoint()
    {
        var s = await TheServerGivenTo(FakeHarness.CommandThatTakesMcpOverHttp());

        Assert.Equal(("http", "cowork", "http://127.0.0.1:5884/mcp"), (s.GetProperty("type").GetString(), s.GetProperty("name").GetString(), s.GetProperty("url").GetString()));
    }

    [Fact]
    public async Task Deliver_ToAHarnessThatTakesHttp_SendsTheTokenAndTheThreadAsHeaders()
    {
        var s = await TheServerGivenTo(FakeHarness.CommandThatTakesMcpOverHttp());

        var headers = NamesAndValues(s.GetProperty("headers"));
        Assert.Equal(("Bearer tok-123", "42"), (headers["Authorization"], headers["X-Cowork-Thread"]));
    }

    [Fact]
    public async Task Deliver_ToAnyOtherHarness_GivesItTheStdioBridgeNamedCowork()
    {
        var s = await TheServerGivenTo(FakeHarness.Command());

        Assert.Equal("cowork", s.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Deliver_ToAnyOtherHarness_PointsTheBridgeAtCoworksEndpoint()
    {
        var s = await TheServerGivenTo(FakeHarness.Command());

        var args = s.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToList();
        Assert.Equal(new[] { "mcp", "http://127.0.0.1:5884/mcp" }, args.TakeLast(2));
    }

    [Fact]
    public async Task Deliver_ToAnyOtherHarness_PutsTheTokenAndTheThreadInTheBridgesEnvironment()
    {
        var s = await TheServerGivenTo(FakeHarness.Command());

        var env = NamesAndValues(s.GetProperty("env"));
        Assert.Equal(("tok-123", "42"), (env["COWORK_MCP_TOKEN"], env["COWORK_MCP_THREAD"]));
    }
}
