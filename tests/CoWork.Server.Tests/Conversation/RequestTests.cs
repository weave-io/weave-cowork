using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// A mention that didn't reach its agent puts a request in the inbox of whoever can fix it (decided 12 December 2026): the agent's owner for an
/// owner-only grant, the project's leads for a members-only grant, the agent's owner if they lead the project (and admins) when the agent isn't in
/// it, whoever manages the channel when the agent isn't in that. No request when the agent has no runner. A request goes once it's fixed, by
/// anyone, or once that person says "Not now"; asked again about the same thing it's still one request.
/// </summary>
public class RequestTests
{
    static Task<ProjectWorld> ReviewerTakingWorkFromAlexOnly() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");

    static async Task<ProjectWorld> JoInTheChannelButNotTheProject()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{w.Jo.Id}", null)).EnsureSuccessStatusCode();
        return w;
    }

    /// <summary>Checkout app with reviewer taking work from members; Sam leads it too; researcher, Alex's agent, isn't in it.</summary>
    static async Task<(ProjectWorld W, FakeRunner Researcher)> ResearcherOutsideCheckoutAppThatSamLeadsToo()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Sam.Id}", new { role = "lead" })).EnsureSuccessStatusCode();
        var researcher = await FakeRunner.Enrol(w.App, w.Alex, "researcher");
        await researcher.Connect();
        return (w, researcher);
    }

    static async Task<JsonElement[]> Requests(Person who) => (await Json(await who.Http.GetAsync("/api/requests"))).EnumerateArray().ToArray();
    static async Task<long> RequestCount(Person who) => (await Json(await who.Http.GetAsync("/api/unread"))).GetProperty("requests").GetInt64();
    static string Reason(JsonElement request) => request.GetProperty("reason").GetString()!;

    [Fact]
    public async Task Refusal_ByAnOwnerOnlyGrant_PutsARequestInTheOwnersInbox()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var post = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));

        var request = Assert.Single(await Requests(w.Alex));
        Assert.Equal(("owner", w.Reviewer.AgentId, w.Rosa.Id, post), (Reason(request), request.GetProperty("agentId").GetInt64(), request.GetProperty("askerId").GetInt64(), request.GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task Refusal_ByAnOwnerOnlyGrant_PutsNoRequestInAnyoneElsesInbox()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");

        Assert.Empty(await Requests(w.Sam));
    }

    [Fact]
    public async Task Request_CountsInTheFixersUnread()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");

        Assert.Equal(1, await RequestCount(w.Alex));
    }

    [Fact]
    public async Task Request_AskedAgainByTheSamePerson_IsStillOne()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");

        var again = Id(await w.Rosa.Post(w.Channel, "@reviewer please?"));

        Assert.Equal(again, Assert.Single(await Requests(w.Alex)).GetProperty("postId").GetInt64());
    }

    [Fact]
    public async Task Request_OnceTheGrantIsWidened_LeavesTheInbox()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        Assert.Empty(await Requests(w.Alex));
    }

    [Fact]
    public async Task Request_PutOffWithNotNow_LeavesTheInbox()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");
        var request = Assert.Single(await Requests(w.Alex)).GetProperty("id").GetInt64();

        (await w.Alex.Http.PostAsync($"/api/requests/{request}/dismiss", null)).EnsureSuccessStatusCode();

        Assert.Empty(await Requests(w.Alex));
    }

    [Fact]
    public async Task Request_PutOffWithNotNow_IsRecordedAsThatPersonsOwn()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");
        var request = Assert.Single(await Requests(w.Alex)).GetProperty("id").GetInt64();

        (await w.Alex.Http.PostAsync($"/api/requests/{request}/dismiss", null)).EnsureSuccessStatusCode();

        Assert.Equal($"person-{w.Alex.Id}", w.App.Sql().ExecuteScalar<string>("SELECT stream_id FROM events WHERE type='RequestDismissed'"));
    }

    [Fact]
    public async Task Request_PutOffBySomeoneItIsNotFor_IsRefused()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");
        var request = Assert.Single(await Requests(w.Alex)).GetProperty("id").GetInt64();

        var r = await w.Sam.Http.PostAsync($"/api/requests/{request}/dismiss", null);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Refusal_ByAMembersOnlyGrant_AsksTheProjectsLeadsToAddWhoeverAsked()
    {
        await using var w = await JoInTheChannelButNotTheProject();

        await w.Jo.Post(w.Channel, "@reviewer please fix the rounding");

        var request = Assert.Single(await Requests(w.Alex));
        Assert.Equal(("members", w.Jo.Id), (Reason(request), request.GetProperty("askerId").GetInt64()));
    }

    [Fact]
    public async Task Refusal_ByAMembersOnlyGrant_DoesNotAskSomeoneWhoIsNotALead()
    {
        await using var w = await JoInTheChannelButNotTheProject();

        await w.Jo.Post(w.Channel, "@reviewer please fix the rounding");

        Assert.Empty(await Requests(w.Rosa));
    }

    [Fact]
    public async Task Request_ToAddWhoeverAsked_LeavesTheInboxOnceTheyAreAdded()
    {
        await using var w = await JoInTheChannelButNotTheProject();
        await w.Jo.Post(w.Channel, "@reviewer please fix the rounding");

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        Assert.Empty(await Requests(w.Alex));
    }

    [Fact]
    public async Task Unreachable_OutsideTheProject_AsksTheOwnerWhoLeadsIt()
    {
        var (w, researcher) = await ResearcherOutsideCheckoutAppThatSamLeadsToo();
        await using var _ = w; await using var __ = researcher;

        await w.Rosa.Post(w.Channel, "@researcher can you look at the refunds?");

        Assert.Equal("project", Reason(Assert.Single(await Requests(w.Alex))));
    }

    [Fact]
    public async Task Unreachable_OutsideTheProject_DoesNotAskALeadWhoDoesNotOwnTheAgent()
    {
        var (w, researcher) = await ResearcherOutsideCheckoutAppThatSamLeadsToo();
        await using var _ = w; await using var __ = researcher;

        await w.Rosa.Post(w.Channel, "@researcher can you look at the refunds?");

        Assert.Empty(await Requests(w.Sam));
    }

    [Fact]
    public async Task Request_ToAddTheAgentToTheProject_LeavesTheInboxOnceItIsAdded()
    {
        var (w, researcher) = await ResearcherOutsideCheckoutAppThatSamLeadsToo();
        await using var _ = w; await using var __ = researcher;
        await w.Rosa.Post(w.Channel, "@researcher can you look at the refunds?");

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{researcher.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        Assert.Empty(await Requests(w.Alex));
    }

    [Fact]
    public async Task Unreachable_OutsideTheChannel_AsksWhoeverManagesIt()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var refunds = await w.Sam.Channel("refunds");

        await w.Rosa.Post(refunds, "@reviewer can you look at the refunds?");

        var request = Assert.Single(await Requests(w.Sam));
        Assert.Equal(("channel", refunds), (Reason(request), request.GetProperty("channelId").GetInt64()));
    }

    [Fact]
    public async Task Request_ToAddTheAgentToTheChannel_LeavesTheInboxOnceItIsAdded()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var refunds = await w.Sam.Channel("refunds");
        await w.Rosa.Post(refunds, "@reviewer can you look at the refunds?");

        (await w.Sam.Http.PutAsync($"/api/channels/{refunds}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();

        Assert.Empty(await Requests(w.Sam));
    }

    [Fact]
    public async Task Unreachable_ForWantOfARunner_AsksNobody()
    {
        await using var w = await ProjectWorld.CheckoutApp();
        var general = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'");
        var scribe = (await Json(await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "scribe", instructions = "Take notes.", harnessCommand = "opencode acp", agentFolder = "/tmp" }))).GetProperty("agentId").GetInt64();
        (await w.Alex.Http.PutAsync($"/api/channels/{general}/members/{scribe}", null)).EnsureSuccessStatusCode();

        await w.Rosa.Post(general, "@scribe take notes please");

        Assert.Empty(await Requests(w.Alex));
    }
}
