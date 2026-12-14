using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Runners;

/// <summary>The runner token a runner gets at enrolment: the server keeps only its hash, and only a token it issued, for an agent that is still
/// there, connects.</summary>
public class RunnerTokenTests
{
    [Fact]
    public async Task Enrol_StoresTheRunnerTokenOnlyAsItsHash()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var r = await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "reviewer", harnessCommand = "opencode acp", agentFolder = "/tmp" });
        var code = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        var enrol = (await (await app.CreateClient().PostAsJsonAsync("/api/runner/enrol", new EnrolRequest(code, "box"))).Content.ReadFromJsonAsync<EnrolResponse>())!;

        using var c = app.Sql();
        var stored = c.ExecuteScalar<string>("SELECT token_hash FROM runner_secrets");
        Assert.NotEqual(enrol.Token, stored);
        Assert.Equal(Tokens.Hash(enrol.Token), stored);
    }

    [Fact]
    public async Task Connect_WithATokenTheServerNeverIssued_IsRefused()
    {
        using var app = new TestApp();
        await app.Setup();
        var stranger = new FakeRunner(app) { Token = "not-a-token" };

        await Assert.ThrowsAnyAsync<Exception>(() => stranger.Connect());
    }

    [Fact]
    public async Task RemoveAgent_WhileItsRunnerIsConnected_TellsTheRunnerItIsRevoked()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        await using var runner = await FakeRunner.Enrol(app, alex, "reviewer");
        await runner.ConnectOverWebSockets();

        (await alex.Http.DeleteAsync($"/api/agents/{runner.AgentId}")).EnsureSuccessStatusCode();

        await runner.Revoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    /// <summary>A runner's connection is let in (its token checked) before the server records it as the agent's runner. A removal that lands in
    /// between finds no runner to tell, so the server tells it itself once it has recorded it.</summary>
    [Fact]
    public async Task RemoveAgent_WhileItsRunnerIsStillConnecting_TellsTheRunnerItIsRevoked()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        await using var runner = await FakeRunner.Enrol(app, alex, "reviewer");
        using var removal = RemoveTheAgentAsItsRunnerConnects(app, runner.AgentId, alex.Id);

        await runner.ConnectOverWebSockets();

        await runner.Revoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Connect_AfterTheAgentIsRemoved_IsRefused()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        await using var runner = await FakeRunner.Enrol(app, alex, "reviewer");
        (await alex.Http.DeleteAsync($"/api/agents/{runner.AgentId}")).EnsureSuccessStatusCode();
        var again = new FakeRunner(app) { Token = runner.Token };

        await Assert.ThrowsAnyAsync<Exception>(() => again.Connect());
    }

    /// <summary>Removes the agent, as its owner would, at the moment the server stores that its runner connected: after the runner was let in
    /// and before the server records the connection as the agent's runner. The store tells subscribers on the writer's own thread, so the
    /// runner's connection waits until the removal is done.</summary>
    static IDisposable RemoveTheAgentAsItsRunnerConnects(TestApp app, long agentId, long ownerId)
    {
        var removed = 0;
        return app.Services.GetRequiredService<IEventStore>().Subscribe(events =>
        {
            if (!events.Any(e => e.Type == "RunnerConnected") || Interlocked.Exchange(ref removed, 1) == 1) return;
            Api.RemoveAgent(agentId, ownerId, app.Services.GetRequiredService<Db>(), app.Services.GetRequiredService<Realtime>()).GetAwaiter().GetResult();
        });
    }
}
