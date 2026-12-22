using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>One turn at a time per thread: what's said in a thread while the agent's turn runs waits, and goes to the harness session when the
/// turn ends.</summary>
public class TurnQueueTests
{
    /// <summary>Alex asks reviewer something; its turn is running (delivered, not ended) when Rosa asks it "second".</summary>
    static async Task<long> ARosaReplyWhileReviewersTurnRuns(PersonalAgentWorld w)
    {
        var thread = (await w.Alex.Post(w.Channel, "@reviewer first")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Rosa.Post(w.Channel, "@reviewer second", thread);
        return thread;
    }

    [Fact]
    public async Task Reply_WhileATurnRuns_IsQueued()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var thread = await ARosaReplyWhileReviewersTurnRuns(w);

        var reviewer = (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];
        Assert.Equal(1, reviewer.GetProperty("queued").GetInt32());
    }

    [Fact]
    public async Task Reply_WhileATurnRuns_StartsNoSecondTurn()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await ARosaReplyWhileReviewersTurnRuns(w);

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnStarted'"));
    }

    [Fact]
    public async Task Reply_WhileATurnRuns_IsDeliveredWhenTheTurnEnds()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await ARosaReplyWhileReviewersTurnRuns(w);

        await w.Reviewer.End(thread);

        Assert.Contains(">@reviewer second<", (await w.Reviewer.NextDelivery()).Text);
    }
}
