using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>
/// Runners and pools say which build they are as they connect, and Where agents run shows it beside the server's (decided 14 December 2026,
/// ideas/version-and-updates, decision 7): the same as the server, older than the server (with what that stops), or "doesn't say its version"
/// for one from before. A personal agent's owner sees the same about their agent's runner.
/// </summary>
public class RunnerVersionTests
{
    const string ServerCommit = "4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e";
    static readonly BuildVersion Server = new(ServerCommit, new DateTimeOffset(2026, 12, 14, 18, 41, 5, TimeSpan.Zero));
    static readonly RunnerVersion FromTheSecondOfDecember = new("1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13", new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), WorkspaceView.Version);
    static readonly RunnerVersion TheServersOwnBuild = new(ServerCommit, Server.Date, WorkspaceView.Version);

    static Task<TeamAgentWorld> AServerBuiltOnTheFourteenth() =>
        TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(services: s => s.AddSingleton(Server)));

    /// <summary>Rosa's personal agent @notes, its runner connected from her machine saying <paramref name="version"/> (null: nothing, as a runner
    /// from before).</summary>
    static async Task<FakeRunner> RosasRunnerConnected(TeamAgentWorld w, RunnerVersion? version)
    {
        var notes = await FakeRunner.Enrol(w.App, w.Rosa, "notes");
        notes.Version = version?.ToHeader();
        await notes.Connect();
        await Wait.Until(async () => (await RunnerIn(w)).GetProperty("online").GetBoolean(), "Rosa's runner to be online");
        return notes;
    }

    static async Task<JsonElement> RunnerIn(TeamAgentWorld w) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/where")).GetProperty("runners").EnumerateArray().Single(r => r.GetProperty("handle").GetString() == "notes");

    static async Task<JsonElement> RunnerVersionIn(TeamAgentWorld w) => (await RunnerIn(w)).GetProperty("version");

    static async Task<JsonElement> PoolVersionIn(TeamAgentWorld w) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/where")).GetProperty("pools")[0].GetProperty("version");

    /// <summary>The last event of a type, as it was stored.</summary>
    static JsonElement TheLast(TeamAgentWorld w, string type)
    {
        using var c = w.App.Sql();
        return JsonDocument.Parse(c.ExecuteScalar<string>("SELECT data FROM events WHERE type=@type ORDER BY position DESC LIMIT 1", new { type })!).RootElement;
    }

    static async Task ThePoolReconnects(TeamAgentWorld w, RunnerVersion? saying)
    {
        await w.Pool.GoOffline();
        await w.Pool.ComeBack(version: saying);
    }

    // ---- a personal agent's runner, in Where agents run ----

    [Fact]
    public async Task WhereAgentsRun_ARunnerThatSaysItsVersion_ShowsItsCommitAndDate()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var version = await RunnerVersionIn(w);

        Assert.Equal(("1b7d3e0", 1796205600000L), (version.GetProperty("shortCommit").GetString(), version.GetProperty("date").GetInt64()));
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerBuiltBeforeTheServer_IsOlderThanTheServer()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var version = await RunnerVersionIn(w);

        Assert.Equal("older", version.GetProperty("compared").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerOfTheServersOwnBuild_IsTheSameAsTheServer()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, TheServersOwnBuild);

        var version = await RunnerVersionIn(w);

        Assert.Equal("same", version.GetProperty("compared").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerFromBeforeVersions_DoesntSayItsVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, version: null);

        var version = await RunnerVersionIn(w);

        Assert.Equal(("unsaid", JsonValueKind.Null), (version.GetProperty("compared").GetString(), version.GetProperty("commit").ValueKind));
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerThatAnswersAnOlderWorkspaceView_SaysPreviewsActionsNeedANewerRunner()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember with { WorkspaceViewVersion = 2 });

        var version = await RunnerVersionIn(w);

        Assert.Equal("Preview’s actions need a newer runner.", version.GetProperty("stops").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerThatAnswersTheServersWorkspaceView_StopsNothing()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var version = await RunnerVersionIn(w);

        Assert.Equal(JsonValueKind.Null, version.GetProperty("stops").ValueKind);
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerThatNeverConnected_ShowsNoVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await FakeRunner.Enrol(w.App, w.Rosa, "notes");

        var runner = await RunnerIn(w);

        Assert.Equal(JsonValueKind.Null, runner.GetProperty("version").ValueKind);
    }

    [Fact]
    public async Task RunnerConnected_FromARunnerThatSaysItsVersion_RecordsTheVersionOnTheEvent()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var recorded = TheLast(w, "RunnerConnected").GetProperty("version");

        Assert.Equal((FromTheSecondOfDecember.Commit, 1796205600000L, WorkspaceView.Version),
            (recorded.GetProperty("commit").GetString(), recorded.GetProperty("date").GetInt64(), recorded.GetProperty("workspaceView").GetInt32()));
    }

    [Fact]
    public async Task RunnerConnected_FromARunnerFromBeforeVersions_KeepsTheEventsOldShape()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, version: null);

        var recorded = TheLast(w, "RunnerConnected");

        Assert.False(recorded.TryGetProperty("version", out _));
    }

    [Fact]
    public async Task WhereAgentsRun_ARunnerThatSaidItsVersionThenReconnectedFromAnOlderBuild_DoesntSayItsVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);
        await notes.Conn!.DisposeAsync();
        await Wait.Until(async () => !(await RunnerIn(w)).GetProperty("online").GetBoolean(), "Rosa's runner to go offline");
        notes.Version = null;

        await notes.Connect();
        await Wait.Until(async () => (await RunnerIn(w)).GetProperty("online").GetBoolean(), "Rosa's runner to be back");

        Assert.Equal("unsaid", (await RunnerVersionIn(w)).GetProperty("compared").GetString());
    }

    // ---- pools ----

    [Fact]
    public async Task WhereAgentsRun_APoolThatSaysItsVersion_IsComparedWithTheServers()
    {
        await using var w = await AServerBuiltOnTheFourteenth();

        await ThePoolReconnects(w, saying: new RunnerVersion(FromTheSecondOfDecember.Commit, FromTheSecondOfDecember.Date));

        var version = await PoolVersionIn(w);
        Assert.Equal(("1b7d3e0", "older"), (version.GetProperty("shortCommit").GetString(), version.GetProperty("compared").GetString()));
    }

    [Fact]
    public async Task WhereAgentsRun_APoolFromBeforeVersions_DoesntSayItsVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();

        await ThePoolReconnects(w, saying: null);

        Assert.Equal("unsaid", (await PoolVersionIn(w)).GetProperty("compared").GetString());
    }

    [Fact]
    public async Task PoolConnected_FromAPoolFromBeforeVersions_KeepsTheEventsOldShape()
    {
        await using var w = await AServerBuiltOnTheFourteenth();

        await ThePoolReconnects(w, saying: null);

        Assert.False(TheLast(w, "PoolConnected").TryGetProperty("version", out _));
    }

    // ---- the agent's owner ----

    [Fact]
    public async Task Activity_ForTheAgentsOwner_SaysItsRunnerIsOlderThanTheServer()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var activity = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{notes.AgentId}/activity");

        Assert.Equal("older", activity.GetProperty("runnerVersion").GetProperty("compared").GetString());
    }

    [Fact]
    public async Task Activity_ForSomeoneWhoIsNeitherTheOwnerNorAnAdmin_DoesNotShowTheRunnersVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        await using var notes = await RosasRunnerConnected(w, FromTheSecondOfDecember);

        var activity = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{notes.AgentId}/activity");

        Assert.Equal(JsonValueKind.Null, activity.GetProperty("runnerVersion").ValueKind);
    }
}
