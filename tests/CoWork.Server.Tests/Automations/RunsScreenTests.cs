using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Automations;

/// <summary>Runs and the run page: everyone in the project reads an automation's runs, each with what started it, and a run's steps and its
/// stream's events; a failed run is a line in Activity for who answered for it and the project's leads.</summary>
public class RunsScreenTests
{
    static async Task<(AutomationsWorld W, long Triage)> OneTriageRun(string fixerTakesWorkFrom = "members")
    {
        var w = await AutomationsWorld.CheckoutApp(fixerTakesWorkFrom);
        var triage = await w.RosaTurnsOnTriage();
        await w.CiPosts();
        await w.RunsOf(triage);
        return (w, triage);
    }

    [Fact]
    public async Task Runs_ForAContributor_ListTheRunWithThePostThatStartedIt()
    {
        var (w, triage) = await OneTriageRun();
        await using var _ = w;

        var run = (await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/automations/{triage}/runs")).GetProperty("runs")[0];

        Assert.Equal((1L, "finished", "checkout-app CI"), (run.GetProperty("n").GetInt64(), run.GetProperty("state").GetString(), run.GetProperty("trigger").GetProperty("author").GetString()));
    }

    [Fact]
    public async Task Runs_ForSomeoneOutsideTheProject_AreNotFound()
    {
        var (w, triage) = await OneTriageRun();
        await using var _ = w;

        var r = await w.Jo.Http.GetAsync($"/api/projects/{w.Project}/automations/{triage}/runs");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RunPage_ListsItsStreamsEvents_WithGiveWorkAsACommand()
    {
        var (w, triage) = await OneTriageRun();
        await using var _ = w;

        var events = (await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/automations/{triage}/runs/1")).GetProperty("events").EnumerateArray()
            .Select(e => $"{e.GetProperty("kind").GetString()} {e.GetProperty("name").GetString()}");

        Assert.Equal(["event RunStarted", "command Give work", "event StepDone", "event RunFinished"], events);
    }

    [Fact]
    public async Task RunPage_StepDone_SaysWhichTaskAcceptedTheWork()
    {
        var (w, triage) = await OneTriageRun();
        await using var _ = w;

        var events = (await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/automations/{triage}/runs/1")).GetProperty("events");

        Assert.StartsWith("step 1 · TaskAccepted in task-", events[2].GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AFailedRun_IsALineInTheActivityOfWhoAnsweredForIt()
    {
        var (w, triage) = await OneTriageRun(fixerTakesWorkFrom: "owner");
        await using var _ = w;

        var line = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/activity")).GetProperty("failedRuns")[0];

        Assert.Equal((triage, 1L, "owner"), (line.GetProperty("automationId").GetInt64(), line.GetProperty("n").GetInt64(), line.GetProperty("why").GetString()));
    }

    [Fact]
    public async Task AFailedRun_IsALineInTheActivityOfTheProjectsLeads()
    {
        var (w, _) = await OneTriageRun(fixerTakesWorkFrom: "owner");
        await using var __ = w;

        var lines = (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/activity")).GetProperty("failedRuns");

        Assert.Equal(1, lines.GetArrayLength());
    }

    [Fact]
    public async Task AFailedRun_IsNoLineForAContributorWhoDidntAnswerForIt()
    {
        var (w, _) = await OneTriageRun(fixerTakesWorkFrom: "owner");
        await using var __ = w;

        var lines = (await w.Sam.Http.GetFromJsonAsync<JsonElement>("/api/activity")).GetProperty("failedRuns");

        Assert.Equal(0, lines.GetArrayLength());
    }
}
