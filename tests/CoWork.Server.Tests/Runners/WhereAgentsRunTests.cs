using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Runners;

/// <summary>"Where agents run", for admins: the runners on people's machines and the pools. A team agent isn't a runner.</summary>
public class WhereAgentsRunTests
{
    /// <summary>The researcher's world, plus reviewer, Alex's personal agent, whose runner is connected from the machine "testbox".</summary>
    static async Task<(TeamAgentWorld World, FakeRunner Reviewer)> APoolAndAConnectedRunner()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        await reviewer.Connect();
        return (w, reviewer);
    }

    /// <summary>"Where agents run" once the runner is registered (just after its handshake).</summary>
    static async Task<JsonElement> WhereOnceTheRunnerIsOnline(TeamAgentWorld w)
    {
        JsonElement where = default;
        await Wait.Until(async () =>
        {
            where = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/where");
            return where.GetProperty("runners")[0].GetProperty("online").GetBoolean();
        }, "the runner to be online");
        return where;
    }

    [Fact]
    public async Task WhereAgentsRun_ForAnAdmin_ListsThePoolWithItsMachineSlotsAndState()
    {
        var (w, reviewer) = await APoolAndAConnectedRunner();
        await using var _ = w; await using var __ = reviewer;

        var pool = (await WhereOnceTheRunnerIsOnline(w)).GetProperty("pools")[0];

        Assert.Equal(("pool-01", "pool-box", 2, true), (pool.GetProperty("name").GetString(), pool.GetProperty("host").GetString(), pool.GetProperty("slots").GetInt32(), pool.GetProperty("online").GetBoolean()));
    }

    [Fact]
    public async Task WhereAgentsRun_ForAnAdmin_ListsTheRunnerWithItsMachine()
    {
        var (w, reviewer) = await APoolAndAConnectedRunner();
        await using var _ = w; await using var __ = reviewer;

        var runner = (await WhereOnceTheRunnerIsOnline(w)).GetProperty("runners")[0];

        Assert.Equal(("reviewer", "testbox", true), (runner.GetProperty("handle").GetString(), runner.GetProperty("host").GetString(), runner.GetProperty("online").GetBoolean()));
    }

    [Fact]
    public async Task WhereAgentsRun_ForAnAdmin_DoesNotListATeamAgentAsARunner()
    {
        var (w, reviewer) = await APoolAndAConnectedRunner();
        await using var _ = w; await using var __ = reviewer;

        var where = await WhereOnceTheRunnerIsOnline(w);

        Assert.Equal(1, where.GetProperty("runners").GetArrayLength());
    }

    [Fact]
    public async Task WhereAgentsRun_ForAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.GetAsync("/api/where");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }
}
