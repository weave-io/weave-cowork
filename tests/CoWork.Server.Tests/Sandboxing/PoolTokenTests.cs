using System.Net;
using System.Net.Http.Json;
using CoWork.Contracts;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A pool's token opens the pool hub and nothing else, and a pool may report only on the sandboxes it was given.</summary>
public class PoolTokenTests
{
    [Fact]
    public async Task PoolToken_OnTheRunnerHub_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.ClientWith(w.Pool.Token).PostAsync("/hubs/runner/negotiate?negotiateVersion=1", null);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task PoolToken_OnTheGateway_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.ClientWith(w.Pool.Token).PostAsJsonAsync("/gateway/v1/chat/completions", new { model = "x", messages = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task PoolToken_OnThePeopleApi_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.ClientWith(w.Pool.Token).GetAsync("/api/bootstrap");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Report_FromAPoolThatWasNotGivenTheSandbox_LeavesItsStateAlone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher look at the cart");
        await using var _ = box;
        await using var other = await FakePool.Enrol(w.App, w.Alex);

        await other.Report(spec.SandboxId, SandboxStates.Suspended);

        Assert.Equal("running", w.Scalar<string>("SELECT state FROM sandboxes WHERE thread_id=@thread", new { thread }));
    }
}
