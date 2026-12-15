using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Pause: an automation whose agent can no longer take work in the project (taken out of it, or removed) is paused with why; it
/// starts no runs, its running runs stop, who answers is told in Activity, and a lead turns it on again once it's fixed. Who answers leaving
/// the project doesn't pause it: the leads answer instead.</summary>
public class PauseTests
{
    static async Task<(AutomationsWorld W, long Triage)> TriageOn()
    {
        var w = await AutomationsWorld.CheckoutApp();
        return (w, await w.RosaTurnsOnTriage());
    }

    static Task<HttpResponseMessage> TakeFixerOut(AutomationsWorld w) => w.Alex.Http.DeleteAsync($"/api/projects/{w.Project}/agents/{w.Fixer.AgentId}");

    static async Task<StoredEvent> Paused(AutomationsWorld w) => await Wait.For(() => w.App.Events("AutomationPaused").FirstOrDefault(), "AutomationPaused");

    [Fact]
    public async Task FixerTakenOutOfTheProject_PausesTheAutomation_SayingWhy()
    {
        var (w, triage) = await TriageOn();
        await using var _ = w;

        (await TakeFixerOut(w)).EnsureSuccessStatusCode();

        var paused = await Paused(w);
        Assert.Equal(($"automation-{triage}", "fixer isn't enabled in Checkout app any more"), (paused.StreamId, paused.Str("reason")));
    }

    [Fact]
    public async Task FixerRemoved_PausesTheAutomation_SayingWhy()
    {
        var (w, _) = await TriageOn();
        await using var __ = w;

        (await w.Alex.Http.DeleteAsync($"/api/agents/{w.Fixer.AgentId}")).EnsureSuccessStatusCode();

        Assert.Equal("fixer was removed", (await Paused(w)).Str("reason"));
    }

    [Fact]
    public async Task APausedAutomation_StartsNoRun()
    {
        var (w, triage) = await TriageOn();
        await using var _ = w;
        await TakeFixerOut(w);
        await Paused(w);

        await w.CiPosts();

        await w.Work();
        Assert.Equal(0, w.RunCount(triage));
    }

    [Fact]
    public async Task ARunningRun_StopsWhenItsAutomationIsPaused()
    {
        var clock = new MovableClock();
        await using var w = await AutomationsWorld.CheckoutApp(clock: clock);
        var digest = await w.RosaTurnsOnTriage(w.Digest(clock.GetUtcNow().AddMinutes(2).ToString("HH:mm")));
        clock.Pass(TimeSpan.FromMinutes(3));
        await w.Work();
        await Wait.Until(() => w.App.Events("TaskAccepted").Count == 1, "fixer to take it");

        await TakeFixerOut(w);

        var failed = (await w.RunsOf(digest)).Single(e => e.Type == "RunFailed");
        Assert.Equal("the automation was paused: fixer isn't enabled in Checkout app any more", failed.Str("reason"));
    }

    [Fact]
    public async Task TurnOn_WhileFixerIsStillOut_IsRefusedWithWhy()
    {
        var (w, triage) = await TriageOn();
        await using var _ = w;
        await TakeFixerOut(w);
        await Paused(w);

        var r = await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{triage}/on", null);

        Assert.Equal((HttpStatusCode.BadRequest, "fixer isn't enabled in this project. A lead can add it in the project's settings."),
            (r.StatusCode, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));
    }

    [Fact]
    public async Task TurnOn_OnceFixerIsBack_TurnsItOn()
    {
        var (w, triage) = await TriageOn();
        await using var _ = w;
        await TakeFixerOut(w);
        await Paused(w);
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Fixer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{triage}/on", null)).EnsureSuccessStatusCode();

        Assert.Equal("on", w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations"));
    }

    [Fact]
    public async Task APausedAutomation_IsALineInTheActivityOfWhoAnswers()
    {
        var (w, triage) = await TriageOn();
        await using var _ = w;
        await TakeFixerOut(w);
        await Paused(w);

        var line = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/activity")).GetProperty("pausedAutomations")[0];

        Assert.Equal((triage, "fixer isn't enabled in Checkout app any more"), (line.GetProperty("automationId").GetInt64(), line.GetProperty("why").GetString()));
    }

    [Fact]
    public async Task WhoAnswersLeavingTheProject_DoesntPauseIt()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage(w.TriageFailedDeploys(whoAnswers: new { kind = "person", personId = w.Sam.Id }));

        (await w.Alex.Http.DeleteAsync($"/api/projects/{w.Project}/members/{w.Sam.Id}")).EnsureSuccessStatusCode();

        await w.Work();
        Assert.Equal(("on", 0), (w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations"), w.App.Events("AutomationPaused").Count));
    }
}
