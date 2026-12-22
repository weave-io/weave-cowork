using System.Net.Http.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using CoWork.Server.Tests.Projects;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Agents;

/// <summary>A reply that mentions an agent reopens a done thread (thread archive, slice 2; one that mentions nobody leaves it done, 22 December
/// 2026): the decision that takes the reply records ThreadReopened in the
/// thread's stream, caused by that reply, and only ThreadReopened reopens it. A stream stored before this change, where a reply reopened the
/// thread with no event, still reads as reopened.</summary>
public class ReplyReopensTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) where Rosa asked reviewer, which takes work from the project's members, for a fix;
    /// reviewer resolved the thread "Rounding fixed" and its turn ended.</summary>
    sealed record ADoneThread(ProjectWorld W, long Thread) : IAsyncDisposable
    {
        public string? TaskState => W.App.Sql().ExecuteScalar<string>("SELECT state FROM tasks WHERE thread_id=@Thread AND agent_id=@a", new { Thread, a = W.Reviewer.AgentId });
        public long? ResolvedPost => W.App.Sql().ExecuteScalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@Thread", new { Thread });
        public List<StoredEvent> Reopened => W.App.Events("ThreadReopened").Where(e => e.StreamId == $"thread-{Thread}").ToList();
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<ADoneThread> ReviewerResolvedRosasThread()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await Resolve(w.App, w.Reviewer, thread, "Rounding fixed");
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn to end");
        return new ADoneThread(w, thread);
    }

    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    [Fact]
    public async Task Reply_ToADoneThread_RecordsThreadReopenedInTheThreadsStream()
    {
        await using var t = await ReviewerResolvedRosasThread();

        await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);

        Assert.Single(t.Reopened);
    }

    [Fact]
    public async Task Reply_ToADoneThread_IsReopenedByWhoeverReplied()
    {
        await using var t = await ReviewerResolvedRosasThread();

        await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);

        Assert.Equal(t.W.Sam.Id, t.Reopened.Single().ActorId);
    }

    [Fact]
    public async Task ThreadReopened_ByAReply_IsCausedByTheReplyTheTaskTook()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var reply = (await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread)).GetProperty("id").GetInt64();

        var took = t.W.App.Events("TaskTookReply").Single(e => e.Long("postId") == reply);
        Assert.Equal(took.Position, t.Reopened.Single().Causation);
    }

    [Fact]
    public async Task ThreadReopened_ByAReply_KeepsTheShapeOfAnyOtherReopen()
    {
        await using var t = await ReviewerResolvedRosasThread();

        await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);

        Assert.Equal($"{{\"threadId\":{t.Thread}}}", t.Reopened.Single().Data.GetRawText());
    }

    [Fact]
    public async Task Reply_ToAThreadThatIsNotDone_RecordsNoThreadReopened()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);

        await w.Sam.Post(w.Channel, "@reviewer it still rounds the tax per line", thread);

        Assert.Empty(w.App.Events("ThreadReopened"));
    }

    [Fact]
    public async Task Reply_ThatNoTaskTakes_LeavesTheThreadDone()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var thread = (await w.Alex.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await Resolve(w.App, w.Reviewer, thread, "Rounding fixed");
        await w.Reviewer.End(thread);

        await w.Sam.Post(w.Channel, "@reviewer it still rounds the tax per line", thread);

        Assert.Equal((0, "done"), (w.App.Events("ThreadReopened").Count, await ThreadStatusReader.StateOf(w.Rosa, thread)));
    }

    [Fact]
    public async Task Reply_ToADoneThread_ThatMentionsNobody_LeavesItDone()
    {
        await using var t = await ReviewerResolvedRosasThread();

        await t.W.Sam.Post(t.W.Channel, "Thanks Rosa, I'll tell finance", t.Thread);

        Assert.Equal((0, "done"), (t.Reopened.Count, t.TaskState));
    }

    [Fact]
    public async Task Edit_ThatTellsTheAgentInADoneThread_RecordsThreadReopened()
    {
        await using var t = await ReviewerResolvedRosasThread();
        var reply = (await t.W.Rosa.Post(t.W.Channel, "@reviewer thanks", t.Thread)).GetProperty("id").GetInt64();
        await t.W.Reviewer.NextDelivery();
        await Resolve(t.W.App, t.W.Reviewer, t.Thread, "Rounding fixed, thanked");
        await t.W.Reviewer.End(t.Thread);

        (await t.W.Rosa.Http.PutAsJsonAsync($"/api/posts/{reply}", new { body = "@reviewer thanks, but the tax still rounds per line" })).EnsureSuccessStatusCode();

        Assert.Equal(2, t.Reopened.Count);
    }

    [Fact]
    public async Task Reply_ToADoneThread_ReopensItsTask()
    {
        await using var t = await ReviewerResolvedRosasThread();
        await t.W.Reviewer.DisposeAsync();          // its runner is offline: the prompt waits, and the task with it

        await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);

        Assert.Equal("accepted", t.TaskState);
    }

    [Fact]
    public async Task TaskTookReply_StoredAfterThisChange_DoesNotReopenTheThreadByItself()
    {
        await using var t = await ReviewerResolvedRosasThread();

        StoreOf(t.W.App).Append(new[] { AReplyTakenWithNoReopen(t) });

        Assert.Equal((true, "done"), (t.ResolvedPost is not null, t.TaskState));
    }

    [Fact]
    public async Task Rebuild_OfAReplyStoredBeforeThisChange_ReopensTheThreadAsItDidThen()
    {
        await using var t = await ReviewerResolvedRosasThread();
        StoreOf(t.W.App).Append(new[] { AReplyTakenWithNoReopen(t) });
        StoredBeforeThisChange(t.W.App);

        StoreOf(t.W.App).RebuildProjections();

        Assert.Equal((null, "accepted", "reopened"), (t.ResolvedPost, t.TaskState, ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("state").GetString()));
    }

    [Fact]
    public async Task Rebuild_OfAReplyStoredBeforeThisChange_SaysWhoseReplyReopenedIt()
    {
        await using var t = await ReviewerResolvedRosasThread();
        StoreOf(t.W.App).Append(new[] { AReplyTakenWithNoReopen(t) });
        StoredBeforeThisChange(t.W.App);

        StoreOf(t.W.App).RebuildProjections();

        Assert.Equal(t.W.Sam.Id, ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("reopenedBy").GetInt64());
    }

    [Fact]
    public async Task Rebuild_AfterAReplyReopenedTheThread_GivesTheSameThreadAndTask()
    {
        await using var t = await ReviewerResolvedRosasThread();
        await t.W.Reviewer.DisposeAsync();
        await t.W.Sam.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);

        StoreOf(t.W.App).RebuildProjections();

        Assert.Equal((null, "accepted", "reopened"), (t.ResolvedPost, t.TaskState, ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("state").GetString()));
    }

    /// <summary>A copy of <paramref name="t"/>'s database as a server from before this change left it (no log_eras, its migration not run), started.</summary>
    sealed class Upgraded : IDisposable
    {
        public TestApp App { get; }
        public long LastPositionBefore { get; }
        readonly string _path;

        public Upgraded(ADoneThread t)
        {
            _path = Path.Combine(Path.GetTempPath(), $"cowork-before-reopen-events-{Guid.NewGuid():N}.db");
            using (var c = t.W.App.Sql()) c.Execute("VACUUM INTO @p", new { p = _path });
            using (var c = new SqliteConnection($"Data Source={_path}"))
            {
                c.Open();
                c.Execute("DROP TABLE log_eras; DELETE FROM schema_migrations WHERE name LIKE '%055_replies_reopen_by_event.sql'");
                LastPositionBefore = c.ExecuteScalar<long>("SELECT MAX(position) FROM events");
            }
            SqliteConnection.ClearAllPools();
            App = new TestApp(existingDb: _path, keyRing: t.W.App.KeyRingDir);
            _ = App.Server;
        }

        public void Dispose()
        {
            App.Dispose(); SqliteConnection.ClearAllPools();
            foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) try { File.Delete(f); } catch { }
        }
    }

    [Fact]
    public async Task Upgrade_KeepsTheOldRuleForEveryEventStoredBefore()
    {
        await using var t = await ReviewerResolvedRosasThread();

        using var up = new Upgraded(t);

        Assert.Equal(up.LastPositionBefore, up.App.Sql().ExecuteScalar<long>("SELECT through_position FROM log_eras WHERE name='replies reopened in projections'"));
    }

    [Fact]
    public async Task Rebuild_AfterTheUpgrade_KeepsTheThreadAnOldReplyReopenedOpen()
    {
        await using var t = await ReviewerResolvedRosasThread();
        StoreOf(t.W.App).Append(new[] { AReplyTakenWithNoReopen(t) });
        StoredBeforeThisChange(t.W.App);
        StoreOf(t.W.App).RebuildProjections();          // the tables as the old server's projections left them
        using var up = new Upgraded(t);

        StoreOf(up.App).RebuildProjections();

        Assert.Null(up.App.Sql().ExecuteScalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@Thread", new { t.Thread }));
    }

    /// <summary>A TaskTookReply as a reply to the done thread stored it before this change: Sam's reply, taken by reviewer, with no ThreadReopened.</summary>
    static NewEvent AReplyTakenWithNoReopen(ADoneThread t) =>
        new($"task-{t.Thread}-{t.W.Reviewer.AgentId}", "TaskTookReply",
            new { threadId = t.Thread, agentId = t.W.Reviewer.AgentId, postId = t.Thread, byAgent = (long?)null, turn = (string?)null, run = (string?)null },
            t.W.Reviewer.AgentId, t.W.Sam.Id, "t-oldreply0001");

    /// <summary>Everything in the log so far was stored before replies recorded ThreadReopened, as on a server upgraded from then.</summary>
    static void StoredBeforeThisChange(TestApp app)
    {
        using var c = app.Sql();
        c.Execute("UPDATE log_eras SET through_position=(SELECT MAX(position) FROM events) WHERE name='replies reopened in projections'");
    }
}
