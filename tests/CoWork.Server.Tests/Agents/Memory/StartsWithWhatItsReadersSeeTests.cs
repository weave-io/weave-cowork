using Dapper;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// What a harness session starts with, where fewer people can talk to the agent than see the thread (Agents; memory, privacy rule 3): everyone
/// who sees the thread reads what the agent writes there, so a memory goes in only where all of them, and everyone who can talk to it, may see it.
/// The demo: reviewer takes work only from Alex, and what Alex told it in his private #leads never reaches a #checkout-app thread Rosa and Sam read.
/// </summary>
public class StartsWithWhatItsReadersSeeTests
{
    const string Budget = "Alex wants refunds kept under the Q4 budget of 40k.";

    /// <summary>reviewer, Alex's personal agent, takes work only from Alex in Checkout app. In his private #leads, Alex told it something it kept
    /// in his own memory, which he marked fine in shared threads.</summary>
    static async Task<ProjectWorld> AlexToldItInHisPrivateLeadsAndMarkedItShared()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var leads = await w.Alex.Channel("leads", priv: true);
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        var thread = (await w.Alex.Post(leads, "@reviewer from now on: keep refunds under the Q4 budget of 40k.")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        var (saved, error) = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = Budget, how = "Alex said so.", kind = "told" }, thread);
        Assert.False(error, saved);
        await w.Alex.MarkFineInSharedThreads(w.App.LastMemoryId());
        await w.Reviewer.End(thread);
        return w;
    }

    [Fact]
    public async Task AMarkedMemoryLearnedInAPrivateChannel_InAThreadOnlyItsOwnerCanTalkToItButOthersSee_IsntStartedWith()
    {
        await using var w = await AlexToldItInHisPrivateLeadsAndMarkedItShared();

        await w.Alex.Post(w.Channel, "@reviewer retry the failed refunds");
        var first = await w.Reviewer.NextDelivery();

        Assert.DoesNotContain("40k", first.Memory ?? "");
    }

    [Fact]
    public async Task AMarkedMemoryLearnedInAPrivateChannel_InThatChannel_IsStartedWith()
    {
        await using var w = await AlexToldItInHisPrivateLeadsAndMarkedItShared();
        var leads = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='leads'");

        await w.Alex.Post(leads, "@reviewer retry the failed refunds");
        var first = await w.Reviewer.NextDelivery();

        Assert.Contains(Budget, first.Memory);
    }
}
