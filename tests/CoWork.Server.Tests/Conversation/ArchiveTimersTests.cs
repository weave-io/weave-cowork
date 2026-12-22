using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Archive done and quiet threads (Conversation, thread archive slice 4): CoWork archives a done thread the setting's time after it was
/// resolved (7 days unless changed), and a thread nobody resolved after 30 days without a post, unless a turn runs or an ask waits in it. It
/// works through Threads to archive; the time is passed in, so nothing here waits for days.</summary>
public class ArchiveTimersTests
{
    const long Day = 24 * 3600 * 1000L, Minute = 60 * 1000L;

    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with one of Rosa's threads with reviewer (Alex's personal agent), started now.</summary>
    sealed record ARosaThread(ProjectWorld W, long Thread) : IAsyncDisposable
    {
        public long StartedAt { get; } = Db.Now();
        public ArchiveTimers Timers => W.App.Services.GetRequiredService<ArchiveTimers>();
        public List<StoredEvent> Archived => W.App.Events("ThreadArchived").Where(e => e.StreamId == $"thread-{Thread}").ToList();
        /// <summary>The automation's round, this long after the thread started.</summary>
        public int TimePasses(long ms) => Timers.Run(StartedAt + ms);
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<(ProjectWorld W, long Thread)> RosaAskedReviewer(ProjectWorld? world = null, string body = "@reviewer please fix the rounding")
    {
        var w = world ?? await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, body));
        await w.Reviewer.NextDelivery();
        return (w, thread);
    }

    static async Task TurnEnds(ProjectWorld w, long thread)
    {
        var ended = w.App.Events("TurnEnded").Count;
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == ended + 1, "the turn to end");
    }

    static async Task<ARosaThread> ADoneThread()
    {
        var (w, thread) = await RosaAskedReviewer();
        await Resolve(w.App, w.Reviewer, thread, "Rounding fixed");
        await TurnEnds(w, thread);
        return new ARosaThread(w, thread);
    }

    static async Task<ARosaThread> AThreadNobodyResolved()
    {
        var (w, thread) = await RosaAskedReviewer();
        await w.Reviewer.Say(thread, "Which currency rounds wrong?");
        await TurnEnds(w, thread);
        return new ARosaThread(w, thread);
    }

    static async Task<JsonElement> ArchivedAs(ARosaThread t) =>
        (await Json(await t.W.Rosa.Http.GetAsync($"/api/threads/{t.Thread}"))).GetProperty("thread").GetProperty("archived");

    // ---- a done thread ----

    [Fact]
    public async Task Run_ADoneThreadResolvedSevenDaysAgo_ArchivesItAsCoWorkBecauseItWasDone()
    {
        await using var t = await ADoneThread();

        t.TimePasses(7 * Day + Minute);

        var archived = t.Archived.Single();
        Assert.Equal(((long?)null, "done", 7 * 24 * 3600L), (archived.ActorId, archived.Str("why"), archived.Long("after")));
    }

    [Fact]
    public async Task Run_ADoneThreadResolvedLessThanSevenDaysAgo_LeavesIt()
    {
        await using var t = await ADoneThread();

        t.TimePasses(6 * Day);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Run_WithTheSettingChanged_ArchivesADoneThreadAfterTheSettingsTime()
    {
        await using var t = await ADoneThread();
        (await t.W.Alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { archiveDoneSeconds = 3600 })).EnsureSuccessStatusCode();

        t.TimePasses(61 * Minute);

        Assert.Equal(3600L, t.Archived.Single().Long("after"));
    }

    [Fact]
    public async Task Run_ADoneThreadReopenedByAReply_LeavesItUntilItIsQuietFor30Days()
    {
        await using var t = await ADoneThread();
        await t.W.Rosa.Post(t.W.Channel, "@reviewer it still rounds the tax per line", t.Thread);
        await t.W.Reviewer.NextDelivery();
        await TurnEnds(t.W, t.Thread);

        t.TimePasses(8 * Day);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Thread_ArchivedBecauseItWasDone_SaysCoWorkDidAfterTheSettingsTime()
    {
        await using var t = await ADoneThread();
        t.TimePasses(7 * Day + Minute);

        var archived = await ArchivedAs(t);

        Assert.Equal((JsonValueKind.Null, "done", 7 * 24 * 3600L), (archived.GetProperty("by").ValueKind, archived.GetProperty("why").GetString(), archived.GetProperty("after").GetInt64()));
    }

    // ---- a thread nobody resolved ----

    [Fact]
    public async Task Run_AThreadNobodyResolvedWithNoPostFor30Days_ArchivesItBecauseItWasQuiet()
    {
        await using var t = await AThreadNobodyResolved();

        t.TimePasses(30 * Day + Minute);

        var archived = t.Archived.Single();
        Assert.Equal(((long?)null, "quiet", 30 * 24 * 3600L), (archived.ActorId, archived.Str("why"), archived.Long("after")));
    }

    [Fact]
    public async Task Run_AThreadNobodyResolvedWithAPostInTheLast30Days_LeavesIt()
    {
        await using var t = await AThreadNobodyResolved();

        t.TimePasses(29 * Day);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Run_AThreadWhoseAgentAnsweredLessThan30DaysAgo_LeavesIt()
    {
        var (w, thread) = await RosaAskedReviewer();
        await using var t = new ARosaThread(w, thread);
        var asked = w.App.Sql().ExecuteScalar<long>("SELECT created_at FROM posts WHERE id=@thread", new { thread });
        await Wait.Until(() => Db.Now() > asked, "the clock to pass Rosa's post");
        await w.Reviewer.Say(thread, "Which currency rounds wrong?");
        await TurnEnds(w, thread);
        var answered = w.App.Events("AgentReplied").Last().OccurredAt;

        t.Timers.Run(answered + 30 * Day - 1);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Run_AQuietThreadWithAPersonalAgent_EndsItsHarnessSessionOnItsRunner()
    {
        await using var t = await AThreadNobodyResolved();

        t.TimePasses(30 * Day + Minute);

        Assert.Equal(t.Thread, (await t.W.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task Run_AThreadWhoseTurnStillRuns_LeavesIt()
    {
        var (w, thread) = await RosaAskedReviewer();
        await using var t = new ARosaThread(w, thread);

        t.TimePasses(31 * Day);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Run_AThreadWhereAnAskWaits_LeavesIt()
    {
        var (w, thread) = await RosaAskedReviewer();
        await using var t = new ARosaThread(w, thread);
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, "req-1", "run bun test", [new PermissionOption("once", "Allow once", "allow_once")]));
        await Wait.Until(() => w.App.Events("PermissionRequested").Count == 1, "the ask");

        t.TimePasses(31 * Day);

        Assert.Empty(t.Archived);
    }

    [Fact]
    public async Task Run_AThreadSomeoneArchived_DoesNotArchiveItAgain()
    {
        await using var t = await ADoneThread();
        (await t.W.Rosa.Http.PostAsync($"/api/threads/{t.Thread}/archive", null)).EnsureSuccessStatusCode();

        t.TimePasses(31 * Day);

        Assert.Equal("person", t.Archived.Single().Str("why"));
    }

    [Fact]
    public async Task Run_WithMoreDueThanOneRound_ArchivesTheOldestFirst()
    {
        await using var t = await AThreadNobodyResolved();
        var (_, second) = await RosaAskedReviewer(t.W, "@reviewer and the refunds?");
        await TurnEnds(t.W, second);
        var (_, third) = await RosaAskedReviewer(t.W, "@reviewer and the receipts?");
        await TurnEnds(t.W, third);

        t.Timers.Run(Db.Now() + 31 * Day, atMost: 2);

        Assert.Equal([t.Thread, second], t.W.App.Events("ThreadArchived").Select(e => e.Long("threadId")).Order().ToArray());
    }

    // ---- the setting ----

    [Fact]
    public async Task ServerSettings_SayWhenADoneThreadIsArchived_SevenDaysUnlessChanged()
    {
        await using var w = await ProjectWorld.CheckoutApp();

        var settings = await Json(await w.Alex.Http.GetAsync("/api/settings/server"));

        Assert.Equal(7 * 24 * 3600, settings.GetProperty("sandboxes").GetProperty("archiveDoneSeconds").GetInt32());
    }

    [Fact]
    public async Task SetSandboxes_WithTheOldNameRetentionSeconds_StillSetsWhenADoneThreadIsArchived()
    {
        await using var w = await ProjectWorld.CheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { retentionSeconds = 600 })).EnsureSuccessStatusCode();

        var settings = await Json(await w.Alex.Http.GetAsync("/api/settings/server"));

        Assert.Equal(600, settings.GetProperty("sandboxes").GetProperty("archiveDoneSeconds").GetInt32());
    }

    // ---- a server from before ----

    /// <summary>A copy of <paramref name="t"/>'s database as a server from before the timers left it (no Threads to archive, its migration not
    /// run), started.</summary>
    sealed class Upgraded : IDisposable
    {
        public TestApp App { get; }
        readonly string _path;

        public Upgraded(ARosaThread t)
        {
            _path = Path.Combine(Path.GetTempPath(), $"cowork-before-archive-timers-{Guid.NewGuid():N}.db");
            using (var c = t.W.App.Sql()) c.Execute("VACUUM INTO @p", new { p = _path });
            using (var c = new SqliteConnection($"Data Source={_path}"))
            {
                c.Open();
                c.Execute("DROP TABLE threads_to_archive; ALTER TABLE threads DROP COLUMN archived_after; DELETE FROM schema_migrations WHERE name LIKE '%059_threads_to_archive.sql'");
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
    public async Task Upgrade_ReadsTheDoneThreadsOfAServerFromBeforeIntoThreadsToArchive()
    {
        await using var t = await ADoneThread();

        using var up = new Upgraded(t);

        Assert.Equal([(t.Thread, "done", 7 * 24 * 3600L)], up.App.Services.GetRequiredService<ArchiveTimers>().Due(t.StartedAt + 7 * Day + Minute));
    }
}
