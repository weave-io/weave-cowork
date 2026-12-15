using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// A runner catches up from its position in the log: a message to an agent whose runner is offline is a reply its task took (TaskTookReply) no turn has started
/// (queued); when the runner connects it is sent exactly that, and its position moves past it; a message put back (the runner couldn't be
/// reached) is queued again and pulls the position back before it.
/// </summary>
public class RunnerPositionTests
{
    sealed record AQueuedMessage(PersonalAgentWorld World, long Position) : IAsyncDisposable
    {
        public long AgentId => World.Reviewer.AgentId;
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex says "@reviewer are you there?" while reviewer's runner is offline.</summary>
    static async Task<AQueuedMessage> AMessageQueuedForAnOfflineRunner()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp(connected: false);
        await w.Alex.Post(w.Channel, "@reviewer are you there?");
        using var c = w.App.Sql();
        var position = c.ExecuteScalar<long>("SELECT position FROM events WHERE type='TaskTookReply' AND json_extract(data,'$.agentId')=@id", new { id = w.Reviewer.AgentId });
        return new AQueuedMessage(w, position);
    }

    /// <summary>The queued message's runner connects and is sent it; the turn has started.</summary>
    static async Task<AQueuedMessage> AQueuedMessageDelivered()
    {
        var q = await AMessageQueuedForAnOfflineRunner();
        await q.World.Reviewer.Connect();
        await q.World.Reviewer.NextDelivery();
        return q;
    }

    /// <summary>The runner couldn't be reached: the turn the delivery started is interrupted and the message requeued.</summary>
    static void PutBack(AQueuedMessage q)
    {
        using var c = q.World.App.Sql();
        var started = c.QuerySingle<(long Position, string Stream, string Turn)>("SELECT position, stream_id, correlation FROM events WHERE type='TurnStarted' AND actor_id=@id", new { id = q.AgentId });
        q.World.App.Services.GetRequiredService<IEventStore>().Append(new[] { new NewEvent(started.Stream, "TurnInterrupted", new { agentId = q.AgentId, requeued = true, reason = "the runner couldn't be reached" }, q.AgentId, null, started.Turn, started.Position) });
    }

    static List<Deliveries.Row> Queued(TestApp app, long agentId) { using var c = app.Sql(); return c.Query<Deliveries.Row>(Deliveries.Queued, new { agentId }).ToList(); }
    static long PositionOf(TestApp app, long agentId) { using var c = app.Sql(); return c.ExecuteScalar<long>("SELECT position FROM runner_positions WHERE agent_id=@agentId", new { agentId }); }

    [Fact]
    public async Task Mention_OfAnAgentWhoseRunnerIsOffline_StartsNoTurn()
    {
        await using var q = await AMessageQueuedForAnOfflineRunner();

        using var c = q.World.App.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnStarted' AND json_extract(data,'$.agentId')=@id", new { id = q.AgentId }));
    }

    [Fact]
    public async Task Queued_ForAnOfflineRunner_IsTheReplyItsTaskTookByItsPosition()
    {
        await using var q = await AMessageQueuedForAnOfflineRunner();

        var queued = Queued(q.World.App, q.AgentId);

        Assert.Equal(new[] { q.Position }, queued.Select(r => r.Position));
    }

    [Fact]
    public async Task Queued_ForAnOfflineRunner_PointsAtTheMessagesPost()
    {
        await using var q = await AMessageQueuedForAnOfflineRunner();
        var post = q.World.App.Sql().ExecuteScalar<long>("SELECT json_extract(data,'$.postId') FROM events WHERE type='MessagePosted'");

        var queued = Queued(q.World.App, q.AgentId);

        Assert.Equal(post, queued[0].PostId);
    }

    [Fact]
    public async Task Queued_ForARunnerThatAnswered_IsEmpty()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery(); await w.Reviewer.End(root);

        var queued = Queued(w.App, w.Reviewer.AgentId);

        Assert.Empty(queued);
    }

    /// <summary>Nothing queued: the position of a runner that answered is at the last thing that happened to it.</summary>
    [Fact]
    public async Task RunnerPosition_AfterItsTurn_IsAtOrPastItsLastTurnStarted()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery(); await w.Reviewer.End(root);

        var position = PositionOf(w.App, w.Reviewer.AgentId);

        using var c = w.App.Sql();
        Assert.True(position >= c.ExecuteScalar<long>("SELECT MAX(position) FROM events WHERE type='TurnStarted' AND actor_id=@id", new { id = w.Reviewer.AgentId }));
    }

    [Fact]
    public async Task Connect_WithAMessageQueued_DeliversIt()
    {
        await using var q = await AMessageQueuedForAnOfflineRunner();

        await q.World.Reviewer.Connect();

        Assert.Contains("are you there?", (await q.World.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Connect_WithAMessageQueued_DeliversItWithThePositionOfTheReplyItsTaskTookAsItsId()
    {
        await using var q = await AMessageQueuedForAnOfflineRunner();

        await q.World.Reviewer.Connect();

        Assert.Equal(q.Position, (await q.World.Reviewer.NextDelivery()).DeliveryId);
    }

    [Fact]
    public async Task Connect_WithAMessageQueued_EmptiesTheQueue()
    {
        await using var q = await AQueuedMessageDelivered();

        var queued = Queued(q.World.App, q.AgentId);

        Assert.Empty(queued);
    }

    [Fact]
    public async Task Connect_WithAMessageQueued_MovesTheRunnerPositionPastIt()
    {
        await using var q = await AQueuedMessageDelivered();

        var position = PositionOf(q.World.App, q.AgentId);

        Assert.True(position >= q.Position);
    }

    [Fact]
    public async Task TurnInterrupted_Requeued_QueuesTheMessageAgain()
    {
        await using var q = await AQueuedMessageDelivered();

        PutBack(q);

        Assert.Equal(new[] { q.Position }, Queued(q.World.App, q.AgentId).Select(r => r.Position));
    }

    [Fact]
    public async Task TurnInterrupted_Requeued_MovesTheRunnerPositionBackBeforeIt()
    {
        await using var q = await AQueuedMessageDelivered();

        PutBack(q);

        Assert.True(PositionOf(q.World.App, q.AgentId) < q.Position);
    }

    [Fact]
    public async Task TurnInterrupted_Requeued_LeavesNoOpenTurn()
    {
        await using var q = await AQueuedMessageDelivered();

        PutBack(q);

        using var c = q.World.App.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE agent_id=@id", new { id = q.AgentId }));
    }
}
