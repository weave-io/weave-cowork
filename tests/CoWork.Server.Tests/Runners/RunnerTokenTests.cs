using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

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
        await runner.Connect();
        var revoked = new TaskCompletionSource();
        runner.Conn!.On("Revoked", () => revoked.TrySetResult());

        (await alex.Http.DeleteAsync($"/api/agents/{runner.AgentId}")).EnsureSuccessStatusCode();

        await revoked.Task.WaitAsync(TimeSpan.FromSeconds(10));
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
}
