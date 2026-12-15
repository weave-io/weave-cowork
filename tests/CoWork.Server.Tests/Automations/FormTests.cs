using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Forms: a lead puts a form in a channel (an automation whose trigger is the form); filling it in posts the answers as the person
/// (FormFilledIn), and that post is the automation's work. "Whoever caused it" answers the agent's asks.</summary>
public class FormTests
{
    [Fact]
    public async Task Fill_PostsTheAnswersInTheChannel_AsThePerson()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());

        var r = await w.Fill(w.Sam, bugs, "The Apple Pay button does nothing on Safari 19", "/checkout/pay", "Customers can't pay with it");

        var postId = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("postId").GetInt64();
        Assert.Equal((w.Sam.Id, w.CheckoutAppChannel), w.App.Sql().QuerySingle<(long, long)>("SELECT author_id, channel_id FROM posts WHERE id=@postId", new { postId }));
    }

    [Fact]
    public async Task Fill_RecordsFormFilledIn_ByThePerson()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());

        await w.Fill(w.Sam, bugs, "The Apple Pay button does nothing", "", "Customers can't pay");

        var filled = w.App.Events("FormFilledIn").Single();
        Assert.Equal(($"automation-{bugs}", w.Sam.Id), (filled.StreamId, filled.ActorId));
    }

    [Fact]
    public async Task Fill_GivesFixerTheWork_AndSamAnswersItsAsks()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());

        await w.Fill(w.Sam, bugs, "The Apple Pay button does nothing", "", "Customers can't pay");

        await w.RunsOf(bugs);
        var accepted = w.App.Events("TaskAccepted").Single();
        Assert.Equal((w.Fixer.AgentId, w.Sam.Id), (accepted.ActorId, accepted.OnBehalfOf));
    }

    [Fact]
    public async Task Fill_WithANamedPersonAnswering_SendsTheAsksToThem()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports(who: "person"));

        await w.Fill(w.Sam, bugs, "The Apple Pay button does nothing", "", "Customers can't pay");

        await w.RunsOf(bugs);
        Assert.Equal(w.Rosa.Id, w.App.Events("TaskAccepted").Single().OnBehalfOf);
    }

    [Fact]
    public async Task Fill_WithoutARequiredAnswer_IsRefusedWithWhich()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());

        var r = await w.Fill(w.Sam, bugs, "The Apple Pay button does nothing", "", "");

        Assert.Equal("Answer “How bad”.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Fill_BySomeoneWhoCantSeeTheChannel_IsNotFound()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());

        var r = await w.Fill(w.Jo, bugs, "It's broken", "", "Very");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Fill_WhileTheAutomationIsOff_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var bugs = await w.RosaTurnsOnTriage(w.BugReports());
        (await w.Rosa.Http.PostAsync($"/api/projects/{w.Project}/automations/{bugs}/off", null)).EnsureSuccessStatusCode();

        var r = await w.Fill(w.Sam, bugs, "It's broken", "", "Very");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Bootstrap_Automations_SayTheFormsQuestions_ForTheComposer()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        await w.RosaTurnsOnTriage(w.BugReports());

        var form = (await w.Sam.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("automations")[0].GetProperty("form");

        Assert.Equal(("Report a checkout bug", 3), (form.GetProperty("title").GetString(), form.GetProperty("questions").GetArrayLength()));
    }
}
