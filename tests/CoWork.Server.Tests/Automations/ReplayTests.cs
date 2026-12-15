using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Try it on past events: the to-do built over the last 14 days, for an automation that isn't saved, with the loop guard, grouping
/// and the hourly limit; it sends nothing.</summary>
public class ReplayTests
{
    static async Task<JsonElement> Replay(AutomationsWorld w, Person by, object body) =>
        await (await by.Http.PostAsJsonAsync($"/api/projects/{w.Project}/automations/replay", body)).Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task Replay_ShowsTheRunsItWouldHaveMade_AndTheRetryItWouldHaveJoined()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.CiPosts("Deploy of checkout-app 51c0aa9 failed at smoke-test");
        await w.CiPosts("Deployed checkout-app 51c0aa9 to staging");
        await w.CiPosts("Deploy of checkout-app 2e8d4b7 failed at smoke-test");
        await w.CiPosts("Deploy of checkout-app 2e8d4b7 failed at smoke-test, retry 2");

        var r = await Replay(w, w.Rosa, w.TriageFailedDeploys(groupBy: "commit"));

        Assert.Equal((2, 1, 1), (r.GetProperty("runs").GetInt32(), r.GetProperty("joined").GetInt32(), r.GetProperty("didntMatch").GetInt32()));
    }

    [Fact]
    public async Task Replay_SendsNothing()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.CiPosts("Deploy of checkout-app 51c0aa9 failed at smoke-test");
        var before = w.App.Sql().ExecuteScalar<long>("SELECT MAX(position) FROM events");

        await Replay(w, w.Rosa, w.TriageFailedDeploys());

        Assert.Equal(before, w.App.Sql().ExecuteScalar<long>("SELECT MAX(position) FROM events"));
    }

    [Fact]
    public async Task Replay_AppliesTheHourlyLimit()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        for (var i = 0; i < 3; i++) await w.CiPosts($"Deploy of checkout-app {i}e8d4b7 failed");

        var r = await Replay(w, w.Rosa, w.TriageFailedDeploys(runsAnHour: 2));

        Assert.Equal((2, 1), (r.GetProperty("runs").GetInt32(), r.GetProperty("skipped").GetInt32()));
    }

    [Fact]
    public async Task Replay_OfAPostThatIsntThere_SaysWhyNot()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Rosa.Http.PostAsJsonAsync($"/api/projects/{w.Project}/automations/replay", new { name = "x", trigger = new { kind = "post" } });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }
}
