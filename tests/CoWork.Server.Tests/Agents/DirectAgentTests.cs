using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// Direct messages with agents (everyday conversation, slice 7). In a direct message between a person and one agent, each message is its
/// own thread with its own harness session. In a direct or group message a personal agent takes work only from its owner and the people its
/// owner let in; anyone else's mention gets a private line, and the owner a request. A team agent needs a project the person is in.
/// </summary>
public class DirectAgentTests
{
    static async Task<long> Start(Person who, object body) =>
        (await (await who.Http.PostAsJsonAsync("/api/direct", body)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    static async Task<long> Posts(Person who, long channel, string body, long? thread = null) => (await who.Post(channel, body, thread)).GetProperty("id").GetInt64();

    [Fact]
    public async Task Message_ToYourOwnAgent_IsGivenToItWithoutAMention()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var dm = await Start(w.Alex, new { memberIds = new[] { w.Reviewer.AgentId } });

        await w.Alex.Post(dm, "Which of our tests are slowest?");

        Assert.Contains("Which of our tests are slowest?", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Messages_ToYourOwnAgent_EachOpenAThreadOfTheirOwn()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var dm = await Start(w.Alex, new { memberIds = new[] { w.Reviewer.AgentId } });

        var first = await Posts(w.Alex, dm, "Summarise today's alerts");
        var second = await Posts(w.Alex, dm, "Which of our tests are slowest?");

        Assert.Equal(new[] { first, second }, w.App.Sql().Query<long>("SELECT root_id FROM threads WHERE channel_id=@dm ORDER BY root_id", new { dm }));
    }

    [Fact]
    public async Task Message_InAGroupWithAnAgent_IsGivenToItOnlyWhenMentioned()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });

        await w.Alex.Post(group, "Coffee at 1:30?");

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM threads WHERE channel_id=@group", new { group }));
    }

    [Fact]
    public async Task Mention_BySomeoneOtherThanItsOwner_InAGroup_IsRefusedAsDirect()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });

        await w.Rosa.Post(group, "@reviewer is the cart test slow too?");

        Assert.Equal("direct", w.App.Events("WorkRefused").Single().Data.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Reply_ThatMentionsIt_BySomeoneOtherThanItsOwner_InAGroupThread_IsRefusedAsDirect()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });
        var thread = await Posts(w.Alex, group, "@reviewer which of our tests are slowest?");
        await w.Reviewer.NextDelivery();

        await w.Rosa.Post(group, "@reviewer and the cart test?", thread);

        Assert.Equal("direct", w.App.Events("WorkRefused").Single().Data.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Mention_BySomeoneOtherThanItsOwner_InAGroup_AsksTheOwnerToLetThemIn()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });
        await w.Rosa.Post(group, "@reviewer is the cart test slow too?");
        await w.App.SettleViews();

        var request = (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/requests")).EnumerateArray().Single();

        Assert.Equal(("direct", w.Rosa.Id), (request.GetProperty("reason").GetString(), request.GetProperty("askerId").GetInt64()));
    }

    [Fact]
    public async Task Allow_ByTheOwner_LetsThatPersonGiveItWorkThere()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });

        (await w.Alex.Http.PutAsync($"/api/direct/{group}/agents/{w.Reviewer.AgentId}/people/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();
        await w.Rosa.Post(group, "@reviewer is the cart test slow too?");

        Assert.Contains("is the cart test slow too?", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Allow_BySomeoneOtherThanItsOwner_IsForbidden()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await Start(w.Alex, new { memberIds = new[] { w.Rosa.Id, w.Reviewer.AgentId } });

        var r = await w.Rosa.Http.PutAsync($"/api/direct/{group}/agents/{w.Reviewer.AgentId}/people/{w.Rosa.Id}", null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Start_WithSomeoneElsesAgentWithoutThem_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var r = await w.Rosa.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.Reviewer.AgentId } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Start_WithATeamAgentAndNoProject_IsABadRequest()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var r = await w.Rosa.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.ResearcherId } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Start_WithATeamAgentInAProjectTheyreIn_WorksInThatProject()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var dm = await Start(w.Rosa, new { memberIds = new[] { w.ResearcherId }, projectId = w.ProjectId });

        Assert.Equal(w.ProjectId, w.App.Sql().ExecuteScalar<long?>("SELECT project_id FROM channels WHERE id=@dm", new { dm }));
    }

    [Fact]
    public async Task Agents_SaysWhichAgentsAPersonMayMessageAndWhyNot()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var reviewer = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/direct/agents")).EnumerateArray().Single(a => a.GetProperty("agentId").GetInt64() == w.Reviewer.AgentId);

        Assert.Equal((false, "Alex's agent: it takes work only from Alex here. Start a conversation with Alex and add it there."),
            (reviewer.GetProperty("mayMessage").GetBoolean(), reviewer.GetProperty("why").GetString()));
    }
}
