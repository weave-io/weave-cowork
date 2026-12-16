using Dapper;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// Forget a person's memory (Agents; memory, slice 2), an automation: whenever a person leaves, every memory of theirs is forgotten, as CoWork,
/// and its text deleted, including what agents learned in their direct messages. The event keeps that something was forgotten, never what.
/// </summary>
public class ForgetAPersonsMemoryTests
{
    const string Dyslexic = "Rosa is dyslexic: write for her in short sentences and lists.";

    static async Task<TeamAgentWorld> RosaToldTheResearcherInHerDirectMessage()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var dm = await w.DirectMessage(w.Rosa, "From now on: I'm dyslexic, so short sentences and lists for me.");
        await dm.RememberWhatTheySaid(Dyslexic);
        await dm.Box.End();
        return w;
    }

    static int KeptOrWaiting(TestApp app, long person) =>
        app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM memories WHERE layer='person' AND owner_id=@person AND state<>'forgotten'", new { person });

    [Fact]
    public async Task PersonRemoved_ForgetsEveryMemoryOfTheirs()
    {
        await using var w = await RosaToldTheResearcherInHerDirectMessage();
        var rosa = w.Rosa.Id;

        (await w.Alex.Http.DeleteAsync($"/api/people/{rosa}")).EnsureSuccessStatusCode();

        await Wait.Until(() => KeptOrWaiting(w.App, rosa) == 0, "Rosa's memory to be forgotten");
    }

    [Fact]
    public async Task PersonRemoved_LeavesNoneOfTheirTextsInTheDatabase()
    {
        await using var w = await RosaToldTheResearcherInHerDirectMessage();
        var rosa = w.Rosa.Id;

        (await w.Alex.Http.DeleteAsync($"/api/people/{rosa}")).EnsureSuccessStatusCode();

        await Wait.Until(() => KeptOrWaiting(w.App, rosa) == 0, "Rosa's memory to be forgotten");
        Assert.Empty(w.App.WhereTheDatabaseHolds("write for her in short sentences"));
    }
}
