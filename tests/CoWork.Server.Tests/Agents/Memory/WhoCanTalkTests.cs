using Dapper;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// Who can talk to it (Agents; memory, slice 2): the people whose posts can reach an agent's harness session in a thread, directly or through
/// another agent there. A direct message's people, for good; in a channel, the people who see it and whose replies the agents' tasks take.
/// </summary>
public class WhoCanTalkTests
{
    static WhoCanTalk.Talkers Of(TestApp app, long thread, long agent)
    {
        using var c = app.Sql();
        return WhoCanTalk.For(new ReadContext(c), thread, agent);
    }

    [Fact]
    public async Task DirectMessage_IsItsOnePerson_ForGood()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var dm = await w.DirectMessage(w.Rosa, "Summarise yesterday's refunds.");

        var talkers = Of(w.App, dm.Thread, w.ResearcherId);

        Assert.True(talkers.OnlyAndForGood(w.Rosa.Id));
    }

    [Fact]
    public async Task ProjectChannel_WithAMembersGrant_IsTheProjectsPeople()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher summarise yesterday's refunds");
        var priya = await t.W.App.Join(t.W.Alex, "priya", "Priya");

        var talkers = Of(t.W.App, t.Thread, t.W.ResearcherId);

        Assert.Equal((true, true, false, false), (talkers.People.Contains(t.W.Rosa.Id), talkers.People.Contains(t.W.Sam.Id), talkers.People.Contains(priya.Id), talkers.Fixed));
    }

    [Fact]
    public async Task ProjectChannel_WithAnOwnerOnlyGrant_LeavesTheProjectsOtherPeopleOut()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher summarise yesterday's refunds");
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/agents/{t.W.ResearcherId}", new { takesWorkFrom = "owner" })).EnsureSuccessStatusCode();

        var talkers = Of(t.W.App, t.Thread, t.W.ResearcherId);

        Assert.DoesNotContain(t.W.Sam.Id, talkers.People);
    }
}
