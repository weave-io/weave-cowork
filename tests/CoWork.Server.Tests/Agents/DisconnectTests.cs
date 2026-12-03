using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// Disconnecting an agent revokes its runner's token, so the runner on the owner's machine stops working. Only a personal agent has a
/// runner of its own: a team agent's threads run in sandboxes on a pool, each with a thread token, so there is nothing to disconnect.
/// </summary>
public class DisconnectTests
{
    sealed record World(TestApp App, Person Alex, long AgentId, FakeRunner? Runner = null) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { if (Runner is not null) await Runner.DisposeAsync(); App.Dispose(); }
    }

    /// <summary>Alex (admin) makes researcher, a team agent that runs on the server's pools.</summary>
    static async Task<World> ResearcherTeamAgent()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        var r = await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "researcher", about = "Reads code and the web", instructions = "Be brief.",
            harnessCommand = "opencode acp", placement = "pool", image = "cowork-sandbox-opencode:2.4.1", model = "claude-haiku-4.5" });
        r.EnsureSuccessStatusCode();
        return new World(app, alex, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64());
    }

    /// <summary>Alex's personal agent reviewer, whose runner enrolled from Alex's machine.</summary>
    static async Task<World> ReviewerPersonalAgent()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        var runner = await FakeRunner.Enrol(app, alex, "reviewer");
        return new World(app, alex, runner.AgentId, runner);
    }

    static Task<HttpResponseMessage> Disconnect(World w) => w.Alex.Http.PostAsync($"/api/agents/{w.AgentId}/disconnect", null);

    static int TokensRevoked(World w)
    {
        using var c = w.App.Sql();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TokenRevoked' AND stream_id=@s", new { s = $"agent-{w.AgentId}" });
    }

    [Fact]
    public async Task Disconnect_ForATeamAgent_IsRefused()
    {
        await using var w = await ResearcherTeamAgent();

        var r = await Disconnect(w);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Disconnect_ForATeamAgent_RecordsNoRevokedRunnerToken()
    {
        await using var w = await ResearcherTeamAgent();

        await Disconnect(w);

        Assert.Equal(0, TokensRevoked(w));
    }

    [Fact]
    public async Task Disconnect_ForAPersonalAgent_RevokesItsRunnersToken()
    {
        await using var w = await ReviewerPersonalAgent();

        var r = await Disconnect(w);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, TokensRevoked(w));
    }
}
