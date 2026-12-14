using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using CoWork.Server.Tests.Sandboxing;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>
/// The runner inside a sandbox says which build it is as it connects (its sandbox image's), SandboxConnected records it, and Where agents run
/// shows it on the sandbox's line beside the server's, by the same rules as a personal agent's runner (ideas/version-and-updates, decision 7):
/// so a pool that starts sandboxes from a stale image is flagged.
/// </summary>
public class SandboxRunnerVersionTests
{
    const string ServerCommit = "4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e";
    static readonly BuildVersion Server = new(ServerCommit, new DateTimeOffset(2026, 12, 14, 18, 41, 5, TimeSpan.Zero));
    static readonly RunnerVersion AnImageFromTheSecondOfDecember = new("1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13", new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), WorkspaceView.Version);
    static readonly RunnerVersion AnImageOfTheServersOwnBuild = new(ServerCommit, Server.Date, WorkspaceView.Version);

    static Task<TeamAgentWorld> AServerBuiltOnTheFourteenth() =>
        TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(services: s => s.AddSingleton(Server)));

    /// <summary>Rosa mentions the researcher, the pool starts the sandbox and its runner connects saying <paramref name="version"/> (null: nothing,
    /// as a runner from before versions).</summary>
    static async Task<(SandboxSpec Spec, FakeSandbox Box)> ARunningSandboxWhoseRunnerSays(TeamAgentWorld w, RunnerVersion? version)
    {
        var (_, create) = await w.Ask(w.Rosa, "@researcher read src/tax.ts");
        var box = await w.Start(create.Spec, version);
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM sandboxes WHERE runner_connected_at IS NOT NULL") == 1, "the sandbox's runner to connect");
        return (create.Spec, box);
    }

    static async Task<JsonElement> SandboxIn(TeamAgentWorld w) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/where")).GetProperty("pools")[0].GetProperty("sandboxes")[0];

    static async Task<JsonElement> SandboxVersionIn(TeamAgentWorld w) => (await SandboxIn(w)).GetProperty("version");

    static JsonElement TheLastSandboxConnected(TeamAgentWorld w)
    {
        using var c = w.App.Sql();
        return JsonDocument.Parse(c.ExecuteScalar<string>("SELECT data FROM events WHERE type='SandboxConnected' ORDER BY position DESC LIMIT 1")!).RootElement;
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxWhoseRunnerSaysAnOlderBuild_IsOlderThanTheServer()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageFromTheSecondOfDecember);
        await using var _box = box;

        var version = await SandboxVersionIn(w);

        Assert.Equal(("1b7d3e0", "older"), (version.GetProperty("shortCommit").GetString(), version.GetProperty("compared").GetString()));
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxWhoseRunnerIsTheServersOwnBuild_IsTheSameAsTheServer()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageOfTheServersOwnBuild);
        await using var _box = box;

        var version = await SandboxVersionIn(w);

        Assert.Equal("same", version.GetProperty("compared").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxWhoseRunnerIsFromBeforeVersions_DoesntSayItsVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, version: null);
        await using var _box = box;

        var version = await SandboxVersionIn(w);

        Assert.Equal(("unsaid", JsonValueKind.Null), (version.GetProperty("compared").GetString(), version.GetProperty("commit").ValueKind));
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxWhoseRunnerAnswersAnOlderWorkspaceView_SaysPreviewsActionsNeedANewerRunner()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageFromTheSecondOfDecember with { WorkspaceViewVersion = 2 });
        await using var _box = box;

        var version = await SandboxVersionIn(w);

        Assert.Equal("Preview’s actions need a newer runner.", version.GetProperty("stops").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxWhoseRunnerHasntConnectedYet_ShowsNoVersion()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, create) = await w.Ask(w.Rosa, "@researcher read src/tax.ts");
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);

        var sandbox = await SandboxIn(w);

        Assert.Equal(JsonValueKind.Null, sandbox.GetProperty("version").ValueKind);
    }

    [Fact]
    public async Task WhereAgentsRun_ASandbox_SaysTheImageItStartsFrom()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageFromTheSecondOfDecember);
        await using var _box = box;

        var sandbox = await SandboxIn(w);

        Assert.Equal("cowork-sandbox-opencode:2.4.1", sandbox.GetProperty("image").GetString());
    }

    [Fact]
    public async Task WhereAgentsRun_ASandboxResumedFromANewerImage_ShowsWhatItsNewRunnerSays()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (spec, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageFromTheSecondOfDecember);
        await using (box) { await box.NextDelivery(); await box.End(); }
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
        await w.Suspended(spec);
        await w.Rosa.Post(w.Channel, "@researcher what was the function called?", spec.ThreadId);

        var resume = await w.Pool.Next<ResumeSandbox>();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM sandboxes WHERE runner_connected_at IS NULL") == 1, "the resume to forget what the last runner said");

        await using var again = await w.Start(resume.Spec, AnImageOfTheServersOwnBuild);
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM sandboxes WHERE runner_connected_at IS NOT NULL") == 1, "the resumed sandbox's runner to connect");

        Assert.Equal("same", (await SandboxVersionIn(w)).GetProperty("compared").GetString());
    }

    [Fact]
    public async Task SandboxConnected_FromARunnerThatSaysItsVersion_RecordsTheVersionOnTheEvent()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, AnImageFromTheSecondOfDecember);
        await using var _box = box;

        var recorded = TheLastSandboxConnected(w).GetProperty("version");

        Assert.Equal((AnImageFromTheSecondOfDecember.Commit, 1796205600000L, WorkspaceView.Version),
            (recorded.GetProperty("commit").GetString(), recorded.GetProperty("date").GetInt64(), recorded.GetProperty("workspaceView").GetInt32()));
    }

    [Fact]
    public async Task SandboxConnected_FromARunnerFromBeforeVersions_KeepsTheEventsOldShape()
    {
        await using var w = await AServerBuiltOnTheFourteenth();
        var (_, box) = await ARunningSandboxWhoseRunnerSays(w, version: null);
        await using var _box = box;

        var recorded = TheLastSandboxConnected(w);

        Assert.False(recorded.TryGetProperty("version", out _));
    }
}
