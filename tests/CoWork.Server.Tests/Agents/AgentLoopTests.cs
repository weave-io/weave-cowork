using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>Agents mentioning agents in a thread: an agent's own post never starts a turn for itself, and agent-to-agent turns stop after three
/// without a person (rule 6) until a person speaks in the thread.</summary>
public class AgentLoopTests
{
    sealed record World(PersonalAgentWorld W, FakeRunner Planner, long Thread) : IAsyncDisposable
    {
        public FakeRunner Reviewer => W.Reviewer;
        public async ValueTask DisposeAsync() { await Planner.DisposeAsync(); await W.DisposeAsync(); }
    }

    /// <summary>reviewer and planner, both Alex's agents, in #checkout-app; Alex asks reviewer to start, and reviewer answers mentioning itself and planner.</summary>
    static async Task<World> ReviewerMentionsItselfAndPlanner()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var planner = await FakeRunner.Enrol(w.App, w.Alex, "planner");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{planner.AgentId}", null)).EnsureSuccessStatusCode();
        await planner.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer start")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "talking to myself @reviewer and to @planner"); await w.Reviewer.End(thread);
        return new World(w, planner, thread);
    }

    /// <summary>The agent takes its turn and answers mentioning the other agent.</summary>
    static async Task Pings(FakeRunner agent, string other, long thread)
    {
        await agent.NextDelivery();
        await agent.Say(thread, $"ping @{other}"); await agent.End(thread);
    }

    /// <summary>Three agent-to-agent turns have run (planner, reviewer, planner) and planner's last answer mentions reviewer again.</summary>
    static async Task<World> ThreeAgentToAgentTurns()
    {
        var w = await ReviewerMentionsItselfAndPlanner();
        await Pings(w.Planner, "reviewer", w.Thread);
        await Pings(w.Reviewer, "planner", w.Thread);
        await Pings(w.Planner, "reviewer", w.Thread);
        return w;
    }

    static int AgentToAgentTurns(World w, long agentId) =>
        w.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TaskTookReply' AND json_extract(data,'$.byAgent') IS NOT NULL AND json_extract(data,'$.agentId')=@agentId", new { agentId });

    static int AgentToAgentTurns(World w) =>
        w.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TaskTookReply' AND json_extract(data,'$.byAgent') IS NOT NULL");

    [Fact]
    public async Task AgentReply_MentioningAnAgentNotInTheChannel_TellsWhoTheTurnWasForThatItCantReachIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await using var scribe = await FakeRunner.Enrol(w.App, w.Alex, "scribe");          // Alex's too, but not in #checkout-app
        await scribe.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer start")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        await w.Reviewer.Say(thread, "@scribe please write this down"); await w.Reviewer.End(thread);

        await w.App.UntilRecorded("MentionUnreachable");
        var unreachable = w.App.Events("MentionUnreachable").Single();
        Assert.Equal((scribe.AgentId, w.Alex.Id), (unreachable.Data.GetProperty("agentId").GetInt64(), unreachable.OnBehalfOf));
    }

    [Fact]
    public async Task AgentReply_AfterThreeAgentTurnsWithoutAPerson_IsNotTakenForTheTurns()
    {
        await using var w = await ThreeAgentToAgentTurns();

        await w.W.App.UntilRecorded("ReplyNotTaken");
        Assert.Equal("turns", w.W.App.Events("ReplyNotTaken").Single().Data.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task AgentReply_MentioningItself_StartsNoTurnForItself()
    {
        await using var w = await ReviewerMentionsItselfAndPlanner();

        Assert.Equal(0, AgentToAgentTurns(w, w.Reviewer.AgentId));
    }

    [Fact]
    public async Task AgentReply_MentioningAnotherAgent_StartsATurnForIt()
    {
        await using var w = await ReviewerMentionsItselfAndPlanner();

        Assert.Equal(1, AgentToAgentTurns(w, w.Planner.AgentId));
    }

    [Fact]
    public async Task AgentReply_AfterThreeAgentToAgentTurns_StartsNoFourth()
    {
        await using var w = await ThreeAgentToAgentTurns();

        Assert.Equal(3, AgentToAgentTurns(w));
    }

    [Fact]
    public async Task Reply_ByAPersonAfterTheLoopStopped_ReachesTheAgentAgain()
    {
        await using var w = await ThreeAgentToAgentTurns();

        await w.W.Alex.Post(w.W.Channel, "@reviewer ok carry on", w.Thread);

        Assert.NotNull(await w.Reviewer.NextDelivery());
    }
}
