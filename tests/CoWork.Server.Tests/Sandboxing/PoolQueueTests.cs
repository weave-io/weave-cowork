using CoWork.Contracts;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A full pool queues new sandboxes in order; when a slot frees, the oldest waiting one starts and the rest move up.</summary>
public class PoolQueueTests
{
    /// <summary>A pool with one slot: Rosa's sandbox has it, then Sam and Alex each ask the researcher something.</summary>
    static async Task<(SandboxSpec First, long Second, long Third)> AFullPoolWithTwoWaiting(TeamAgentWorld w)
    {
        var (_, create) = await w.Ask(w.Rosa, "@researcher first");
        var second = (await w.Sam.Post(w.Channel, "@researcher second")).GetProperty("id").GetInt64();
        var third = (await w.Alex.Post(w.Channel, "@researcher third")).GetProperty("id").GetInt64();
        return (create.Spec, second, third);
    }

    /// <summary>The first sandbox answers and is suspended: its slot is free.</summary>
    static async Task FreeTheSlot(TeamAgentWorld w, SandboxSpec first)
    {
        await using (var box = await w.Start(first)) { await box.NextDelivery(); await box.End(); }
        await w.Suspended(first);
    }

    static long CardOf(TeamAgentWorld w, long thread) => w.Scalar<long>("SELECT post_id FROM sandboxes WHERE thread_id=@thread", new { thread });

    [Fact]
    public async Task Mention_WhenThePoolIsFull_AsksThePoolForNothingMore()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);

        await AFullPoolWithTwoWaiting(w);

        Assert.False(w.Pool.HasMore);
    }

    [Fact]
    public async Task SandboxCard_WhenThePoolIsFull_SaysItsPlaceInLine()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);

        var (_, second, third) = await AFullPoolWithTwoWaiting(w);

        Assert.Equal("Waiting for room on pool-01 (1 of 1 busy), 1st in line", TeamAgentWorld.Step(w.Card(CardOf(w, second)), "pool"));
        Assert.Equal("Waiting for room on pool-01 (1 of 1 busy), 2nd in line", TeamAgentWorld.Step(w.Card(CardOf(w, third)), "pool"));
    }

    [Fact]
    public async Task SlotFreed_WhenSandboxesWait_StartsTheOldestWaiting()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);
        var (first, second, _) = await AFullPoolWithTwoWaiting(w);

        await FreeTheSlot(w, first);

        Assert.Equal(second, (await w.Pool.Next<CreateSandbox>()).Spec.ThreadId);
    }

    [Fact]
    public async Task SlotFreed_WhenSandboxesWait_StartsOnlyOne()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);
        var (first, _, _) = await AFullPoolWithTwoWaiting(w);

        await FreeTheSlot(w, first);
        await w.Pool.Next<CreateSandbox>();

        Assert.False(w.Pool.HasMore);
    }

    [Fact]
    public async Task SlotFreed_TheStartedSandboxsCardSaysThePoolHasRoom()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);
        var (first, second, _) = await AFullPoolWithTwoWaiting(w);

        await FreeTheSlot(w, first);
        await w.Pool.Next<CreateSandbox>();

        Assert.Equal("pool-01 has room (1 of 1 sandboxes free)", TeamAgentWorld.Step(w.Card(CardOf(w, second)), "pool"));
    }

    [Fact]
    public async Task SlotFreed_TheLastWaitingMovesUpInLine()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);
        var (first, _, third) = await AFullPoolWithTwoWaiting(w);

        await FreeTheSlot(w, first);
        await w.Pool.Next<CreateSandbox>();

        Assert.Equal("Waiting for room on pool-01 (1 of 1 busy), 1st in line", TeamAgentWorld.Step(w.Card(CardOf(w, third)), "pool"));
    }
}
