using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// Rebuilding the projections while a reply still waits for an agent gives the runner position the live server had: replaying an event sees
/// only the events up to it, never a message that was queued after it.
/// </summary>
public class RunnerPositionRebuildTests
{
    sealed record AReplyWaitingForABusyRunner(PersonalAgentWorld World, long WaitingAt) : IAsyncDisposable
    {
        public long AgentId => World.Reviewer.AgentId;
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex asks reviewer something; while its turn is still open, Rosa replies in the thread, and the reply waits for it.</summary>
    static async Task<AReplyWaitingForABusyRunner> RosaRepliesWhileReviewerIsBusy()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer what does the checkout do?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Rosa.Post(w.Channel, "@reviewer and the tests?", root);
        using var c = w.App.Sql();
        var waiting = c.ExecuteScalar<long>("SELECT MAX(position) FROM events WHERE type='MessageDelivered' AND json_extract(data,'$.agentId')=@id", new { id = w.Reviewer.AgentId });
        return new AReplyWaitingForABusyRunner(w, waiting);
    }

    static void Rebuild(TestApp app) => app.Services.GetRequiredService<IEventStore>().RebuildProjections();
    static long PositionOf(TestApp app, long agentId) { using var c = app.Sql(); return c.ExecuteScalar<long>("SELECT position FROM runner_positions WHERE agent_id=@agentId", new { agentId }); }
    static List<long> Queued(TestApp app, long agentId) { using var c = app.Sql(); return c.Query<Deliveries.Row>(Deliveries.Queued, new { agentId }).Select(r => r.Position).ToList(); }

    [Fact]
    public async Task ABusyRunner_HasTheReplyWaiting()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();

        var queued = Queued(q.World.App, q.AgentId);

        Assert.Equal(new[] { q.WaitingAt }, queued);
    }

    [Fact]
    public async Task RebuildProjections_WithAReplyWaitingForABusyRunner_GivesTheSameRunnerPosition()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();
        var before = PositionOf(q.World.App, q.AgentId);

        Rebuild(q.World.App);

        Assert.Equal(before, PositionOf(q.World.App, q.AgentId));
    }

    [Fact]
    public async Task RebuildProjections_WithAReplyWaitingForABusyRunner_GivesTheSameTables()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();
        var before = ServerSnapshot.Tables(q.World.App.DbPath);

        Rebuild(q.World.App);

        Assert.Equal(before, ServerSnapshot.Tables(q.World.App.DbPath));
    }

    [Fact]
    public async Task RebuildProjections_WithAReplyWaitingForABusyRunner_KeepsTheReplyWaiting()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();

        Rebuild(q.World.App);

        Assert.Equal(new[] { q.WaitingAt }, Queued(q.World.App, q.AgentId));
    }

    [Fact]
    public async Task RebuildProjections_AfterTheWaitingReplyIsDelivered_GivesTheSameRunnerPosition()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();
        await q.World.Reviewer.End(RootOf(q)); await q.World.Reviewer.NextDelivery();
        var before = PositionOf(q.World.App, q.AgentId);

        Rebuild(q.World.App);

        Assert.Equal(before, PositionOf(q.World.App, q.AgentId));
    }

    [Fact]
    public async Task RebuildProjections_WithTheOpenTurnPutBackWhileAReplyWaits_GivesTheSameRunnerPosition()
    {
        await using var q = await RosaRepliesWhileReviewerIsBusy();
        PutBackTheOpenTurn(q);
        var before = PositionOf(q.World.App, q.AgentId);

        Rebuild(q.World.App);

        Assert.Equal(before, PositionOf(q.World.App, q.AgentId));
    }

    static long RootOf(AReplyWaitingForABusyRunner q) { using var c = q.World.App.Sql(); return c.ExecuteScalar<long>("SELECT root_id FROM threads"); }

    /// <summary>The runner couldn't be reached: the open turn is interrupted and its message requeued.</summary>
    static void PutBackTheOpenTurn(AReplyWaitingForABusyRunner q)
    {
        using var c = q.World.App.Sql();
        var started = c.QuerySingle<(long Position, string Stream, string Turn)>("SELECT position, stream_id, correlation FROM events WHERE type='TurnStarted' AND actor_id=@id", new { id = q.AgentId });
        q.World.App.Services.GetRequiredService<IEventStore>().Append(new[] { new NewEvent(started.Stream, "TurnInterrupted", new { agentId = q.AgentId, requeued = true, reason = "the runner couldn't be reached" }, q.AgentId, null, started.Turn, started.Position) });
    }
}
