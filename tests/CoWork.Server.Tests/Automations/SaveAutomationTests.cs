using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Save automation, Turn on, Turn off: only the project's leads; saving checks what a run will need.</summary>
public class SaveAutomationTests
{
    static async Task<string> Refusal(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    [Fact]
    public async Task Save_ByALead_RecordsVersion1InTheAutomationsStream()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var id = (await (await w.Save(w.Rosa, w.TriageFailedDeploys())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var saved = w.App.Events("AutomationSaved").Single();
        Assert.Equal(($"automation-{id}", 1L, w.Rosa.Id), (saved.StreamId, saved.Long("version"), saved.ActorId));
    }

    [Fact]
    public async Task Save_AgainWithChanges_RecordsTheNextVersion()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var id = await w.RosaTurnsOnTriage();

        (await w.Rosa.Http.PutAsJsonAsync($"/api/projects/{w.Project}/automations/{id}", w.TriageFailedDeploys("Triage every failed deploy"))).EnsureSuccessStatusCode();

        Assert.Equal(2L, w.App.Events("AutomationSaved")[^1].Long("version"));
    }

    [Fact]
    public async Task Save_ANewOne_IsOff()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        (await w.Save(w.Rosa, w.TriageFailedDeploys())).EnsureSuccessStatusCode();

        Assert.Equal("off", w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations"));
    }

    [Fact]
    public async Task Save_ByAContributor_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Sam, w.TriageFailedDeploys());

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Save_BySomeoneOutsideTheProject_IsNotFound()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Jo, w.TriageFailedDeploys());

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Save_GivingWorkToAnAgentNotEnabledInTheProject_IsRefusedWithWhy()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");

        var r = await w.Save(w.Rosa, w.TriageFailedDeploys(agent: reviewer.AgentId));

        Assert.Equal("reviewer isn't enabled in this project. A lead can add it in the project's settings.", await Refusal(r));
    }

    [Fact]
    public async Task Save_GivingWorkToAnAgentThatCantSeeTheChannel_IsRefusedWithWhy()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var incidents = await w.Rosa.Channel("incidents", priv: true);
        (await w.Rosa.Http.PutAsJsonAsync($"/api/channels/{incidents}/project", new { projectId = w.Project })).EnsureSuccessStatusCode();

        var r = await w.Save(w.Rosa, w.TriageFailedDeploys(channel: incidents, author: new { kind = "anyone" }));

        Assert.Equal("fixer can't see #incidents. Whoever manages #incidents can add it in the channel's settings.", await Refusal(r));
    }

    [Fact]
    public async Task Save_WatchingAChannelOutsideTheProject_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var releases = await w.Alex.Channel("releases");

        var r = await w.Save(w.Rosa, w.TriageFailedDeploys(channel: releases, author: new { kind = "anyone" }));

        Assert.Equal("Pick a channel of this project.", await Refusal(r));
    }

    [Fact]
    public async Task Save_WithWhoAnswersOutsideTheProject_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Rosa, w.TriageFailedDeploys(whoAnswers: new { kind = "person", personId = w.Jo.Id }));

        Assert.Equal("Who answers has to be in the project.", await Refusal(r));
    }

    [Fact]
    public async Task Save_WithANameTheProjectAlreadyHas_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage();

        var r = await w.Save(w.Alex, w.TriageFailedDeploys());

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task TurnOn_ByALead_RecordsAutomationTurnedOn()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var id = await w.RosaTurnsOnTriage();

        Assert.Equal(($"automation-{id}", "on"), (w.App.Events("AutomationTurnedOn").Single().StreamId, w.App.Sql().ExecuteScalar<string>("SELECT state FROM automations")));
    }

    [Fact]
    public async Task TurnOff_ByAContributor_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var id = await w.RosaTurnsOnTriage();

        var r = await w.Sam.Http.PostAsync($"/api/projects/{w.Project}/automations/{id}/off", null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task List_ForAContributor_ShowsEveryAutomationButNotToChange()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage();

        var list = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/automations");

        Assert.Equal((false, "Triage failed deploys"), (list.GetProperty("canManage").GetBoolean(), list.GetProperty("automations")[0].GetProperty("name").GetString()));
    }

    [Fact]
    public async Task List_ForSomeoneOutsideTheProject_IsNotFound()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Jo.Http.GetAsync($"/api/projects/{w.Project}/automations");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    /// <summary>The builder saves back what it read: an automation's view says everything its definition holds (a schedule's days, time and
    /// zone; an approval's words; a post step's channel and whose answer).</summary>
    [Fact]
    public async Task Save_WhatTheViewSays_KeepsTheDefinitionAsItWas()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var digest = await w.RosaTurnsOnTriage(w.Digest("16:00"));
        var before = w.App.Sql().ExecuteScalar<string>("SELECT definition FROM automations");
        var view = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/automations/{digest}")).GetProperty("automation");

        (await w.Rosa.Http.PutAsJsonAsync($"/api/projects/{w.Project}/automations/{digest}", view)).EnsureSuccessStatusCode();

        Assert.Equal(before, w.App.Sql().ExecuteScalar<string>("SELECT definition FROM automations"));
    }
}
