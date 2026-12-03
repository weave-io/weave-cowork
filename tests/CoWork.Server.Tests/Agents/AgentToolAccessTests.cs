using System.Net;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>Who may call CoWork's MCP tools: a team agent's sandbox with its thread token, a personal agent's runner with its runner token for a
/// thread the agent is in. Nothing else opens them: no token, a thread it isn't in, no thread, a pool's token, a person's sign-in.</summary>
public class AgentToolAccessTests
{
    sealed record World(TeamAgentWorld W, FakeRunner Reviewer, long Thread) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); await W.DisposeAsync(); }
    }

    /// <summary>The researcher's world, plus reviewer (Alex's personal agent) in #checkout-app working on a thread Alex started.</summary>
    static async Task<World> ReviewerWorkingOnAlexsThread()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer read the channel and resolve this")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        return new World(w, reviewer, thread);
    }

    [Fact]
    public async Task Tool_WithTheRunnersTokenForAThreadTheAgentIsIn_Works()
    {
        await using var w = await ReviewerWorkingOnAlexsThread();

        var (read, error) = await McpCall.Tool(w.W.App, w.Reviewer.Token, "cowork_read_channel", new { }, w.Thread);

        Assert.False(error);
        Assert.Contains("Alex: @reviewer read the channel", read);
    }

    [Fact]
    public async Task Mcp_WithTheRunnersTokenForAThreadTheAgentIsNotIn_IsUnauthorized()
    {
        await using var w = await ReviewerWorkingOnAlexsThread();
        var other = (await w.W.Rosa.Post(w.W.Channel, "just a note")).GetProperty("id").GetInt64();

        var (status, _) = await McpCall.Send(w.W.App, w.Reviewer.Token, "tools/list", null, other);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Mcp_WithTheRunnersTokenAndNoThread_IsUnauthorized()
    {
        await using var w = await ReviewerWorkingOnAlexsThread();

        var (status, _) = await McpCall.Send(w.W.App, w.Reviewer.Token, "tools/list");

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Mcp_WithAPoolsToken_IsUnauthorized()
    {
        await using var w = await ReviewerWorkingOnAlexsThread();

        var (status, _) = await McpCall.Send(w.W.App, w.W.Pool.Token, "tools/list", null, w.Thread);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    /// <summary>A person's sign-in cookie isn't a token.</summary>
    [Fact]
    public async Task Mcp_WithAPersonsSignIn_IsUnauthorized()
    {
        await using var w = await ReviewerWorkingOnAlexsThread();

        var r = await w.W.Alex.Http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/list" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Mcp_WithoutAToken_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var r = await w.App.CreateClient().PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", method = "notifications/initialized" });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
