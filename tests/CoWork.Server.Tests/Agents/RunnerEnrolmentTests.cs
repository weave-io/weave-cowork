using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// A runner enrols with a one-time code and then speaks for its agent with a runner token. Only a personal agent has a runner: a team
/// agent's threads run in sandboxes on a pool, each with its own thread token. So no code is issued for a team agent, no code enrols a
/// runner for one, and a runner token for a team agent (one issued before this was refused) opens neither the runner hub nor CoWork's tools,
/// nor does the machine such a runner enrolled from show as the team agent's.
/// </summary>
public class RunnerEnrolmentTests
{
    sealed record World(TestApp App, Person Alex, long AgentId) : IDisposable
    {
        public void Dispose() => App.Dispose();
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

    /// <summary>Alex's personal agent reviewer, whose runner hasn't connected yet.</summary>
    static async Task<World> ReviewerPersonalAgent()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        var r = await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "reviewer", instructions = "Be brief.", harnessCommand = "opencode acp", agentFolder = "/tmp" });
        r.EnsureSuccessStatusCode();
        return new World(app, alex, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64());
    }

    /// <summary>A code for the agent as one issued before the server refused them for a team agent: stored hashed, not yet expired.</summary>
    static string ACodeIssuedEarlierFor(TestApp app, long agentId)
    {
        const string code = "HNWB-DAYC";
        using var c = app.Sql();
        c.Execute("INSERT INTO runner_secrets(agent_id, code_hash) VALUES (@agentId, @h) ON CONFLICT(agent_id) DO UPDATE SET code_hash=@h", new { agentId, h = Tokens.Hash(code) });
        c.Execute("UPDATE agents SET code_expires=@exp WHERE member_id=@agentId", new { agentId, exp = Db.Now() + 10 * 60_000 });
        return code;
    }

    /// <summary>A runner token for the agent as one a runner got by enrolling before the server refused that for a team agent.</summary>
    static string ARunnerTokenIssuedEarlierFor(TestApp app, long agentId)
    {
        var token = Tokens.NewToken();
        using var c = app.Sql();
        c.Execute("INSERT INTO runner_secrets(agent_id, token_hash) VALUES (@agentId, @h) ON CONFLICT(agent_id) DO UPDATE SET token_hash=@h", new { agentId, h = Tokens.Hash(token) });
        return token;
    }

    static Task<HttpResponseMessage> AskForACode(World w) => w.Alex.Http.PostAsync($"/api/agents/{w.AgentId}/code", null);

    static Task<HttpResponseMessage> Enrol(World w, string code) => w.App.CreateClient().PostAsJsonAsync("/api/runner/enrol", new EnrolRequest(code, "alex-laptop"));

    [Fact]
    public async Task Code_ForATeamAgent_IsRefused()
    {
        using var w = await ResearcherTeamAgent();

        var r = await AskForACode(w);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Code_ForATeamAgent_StoresNoCode()
    {
        using var w = await ResearcherTeamAgent();

        await AskForACode(w);

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM runner_secrets WHERE agent_id=@id", new { id = w.AgentId }));
    }

    [Fact]
    public async Task Code_ForAPersonalAgent_GivesTheCommandThatConnectsItsRunner()
    {
        using var w = await ReviewerPersonalAgent();

        var r = await AskForACode(w);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.StartsWith("cowork-runner connect ", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("command").GetString());
    }

    [Fact]
    public async Task Enrol_WithACodeForATeamAgent_IsRefused()
    {
        using var w = await ResearcherTeamAgent();
        var code = ACodeIssuedEarlierFor(w.App, w.AgentId);

        var r = await Enrol(w, code);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Enrol_WithACodeForATeamAgent_StoresNoRunnerToken()
    {
        using var w = await ResearcherTeamAgent();
        var code = ACodeIssuedEarlierFor(w.App, w.AgentId);

        await Enrol(w, code);

        Assert.Null(w.App.Sql().ExecuteScalar<string?>("SELECT token_hash FROM runner_secrets WHERE agent_id=@id", new { id = w.AgentId }));
    }

    [Fact]
    public async Task Enrol_WithACodeForAPersonalAgent_GivesItsRunnerAToken()
    {
        using var w = await ReviewerPersonalAgent();
        var code = (await (await AskForACode(w)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var r = await Enrol(w, code);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(w.AgentId, (await r.Content.ReadFromJsonAsync<EnrolResponse>())!.AgentId);
    }

    [Fact]
    public async Task RunnerHub_WithARunnerTokenOfATeamAgent_RefusesTheConnection()
    {
        using var w = await ResearcherTeamAgent();
        var token = ARunnerTokenIssuedEarlierFor(w.App, w.AgentId);
        await using var hub = FakePool.HubFor(w.App, "/hubs/runner", token);

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }

    [Fact]
    public async Task Tools_WithARunnerTokenOfATeamAgent_AreRefusedInItsThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _) = await w.Ask(w.Rosa, "@researcher where is tax rounded?");
        var token = ARunnerTokenIssuedEarlierFor(w.App, w.ResearcherId);

        var (status, _) = await McpCall.Send(w.App, token, "tools/call", new { name = "cowork_read_channel", arguments = new { } }, thread);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task Members_ForATeamAgentWhoseRunnerEnrolledEarlier_NameNoMachine()
    {
        using var w = await ResearcherTeamAgent();
        using (var c = w.App.Sql()) c.Execute("UPDATE agents SET runner_host='alex-laptop' WHERE member_id=@id", new { id = w.AgentId });

        var boot = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        var researcher = boot.GetProperty("members").EnumerateArray().Single(m => m.GetProperty("id").GetInt64() == w.AgentId);
        Assert.Equal(JsonValueKind.Null, researcher.GetProperty("runnerHost").ValueKind);
    }
}
