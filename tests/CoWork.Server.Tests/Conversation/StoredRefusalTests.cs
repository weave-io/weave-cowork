using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Refusals stored before private lines (12 December 2026) were read as a notice by the agent, in a thread opened for it. They are read the new
/// way: after the upgrade, and after a rebuild of the inline projections, the notice and a thread that held nothing else are gone; whoever asked
/// has a private line; nobody gets a request for them. A thread someone used later stays.
/// </summary>
public class StoredRefusalTests
{
    const long Notice = 900_001;

    /// <summary>Rosa's post in #checkout-app, then what the server before private lines recorded for "@reviewer" on it: the thread it opened and
    /// the refusal (reviewer takes work from Alex only).</summary>
    static IReadOnlyList<NewEvent> AnOldRefusal(ProjectWorld w, long root) => new[]
    {
        new NewEvent($"thread-{root}", "ThreadStarted", new { rootId = root, channelId = w.Channel, startedBy = w.Rosa.Id, slug = "please-fix" }, w.Rosa.Id),
        new NewEvent($"thread-{root}", "WorkRefused", new
        {
            agentId = w.Reviewer.AgentId, ownerId = w.Alex.Id, channelId = w.Channel, projectId = w.Project, postId = Notice, askedIn = root,
            grant = "owner", reply = "reviewer only takes work from Alex.",
        }, w.Reviewer.AgentId, w.Rosa.Id),
    };

    static NewEvent ALaterReply(ProjectWorld w, long root) =>
        new($"thread-{root}", "MessagePosted", new { postId = Notice + 1, channelId = w.Channel, threadId = root, body = "never mind, @sam?", mentions = new[] { "sam" } }, w.Rosa.Id);

    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    static async Task<long> RosasPost(ProjectWorld w) => (await w.Rosa.Post(w.Channel, "please fix the rounding")).GetProperty("id").GetInt64();

    static int Count(TestApp app, string sql, object args) { using var c = app.Sql(); return c.ExecuteScalar<int>(sql, args); }

    // ---- a rebuild of the inline projections ----

    [Fact]
    public async Task Rebuild_OfAThreadAnOldRefusalOpened_LeavesNoThread()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);
        StoreOf(w.App).Append(AnOldRefusal(w, root));

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(0, Count(w.App, "SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }));
    }

    [Fact]
    public async Task Rebuild_OfAnOldRefusal_WritesNoNotice()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);
        StoreOf(w.App).Append(AnOldRefusal(w, root));

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(0, Count(w.App, "SELECT COUNT(*) FROM posts WHERE kind='notice'", new { }));
    }

    [Fact]
    public async Task Rebuild_OfAThreadAnOldRefusalOpenedThatSomeoneRepliedInLater_KeepsIt()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);
        StoreOf(w.App).Append(AnOldRefusal(w, root).Append(ALaterReply(w, root)).ToList());

        StoreOf(w.App).RebuildProjections();

        Assert.Equal(1, Count(w.App, "SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }));
    }

    // ---- the upgrade ----

    /// <summary>A copy of <paramref name="w"/>'s database as the server before private lines left it, with an old refusal on Rosa's post, started
    /// by the new server. The copy is deleted on dispose.</summary>
    sealed class Upgraded : IDisposable
    {
        public TestApp App { get; }
        readonly string _path;

        public Upgraded(ProjectWorld w, long root)
        {
            _path = Path.Combine(Path.GetTempPath(), $"cowork-before-private-lines-{Guid.NewGuid():N}.db");
            using (var c = w.App.Sql()) c.Execute("VACUUM INTO @p", new { p = _path });
            using (var c = new SqliteConnection($"Data Source={_path}"))
            {
                c.Open();
                c.Execute(@"DROP TABLE refusals; DROP TABLE refusal_dismissals; DROP TABLE refusal_settings;
                    DELETE FROM projection_checkpoints WHERE name='refusals'; DELETE FROM schema_migrations WHERE name LIKE '%020_mentions_that_cant_reach.sql'");
                var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var (e, v) in AnOldRefusal(w, root).Select((e, i) => (e, i + 1)))
                    c.Execute(@"INSERT INTO events(stream_id, version, type, schema, data, actor_id, on_behalf_of, occurred_at) VALUES (@s,@v,@t,1,@d,@a,@b,@at)",
                        new { s = e.StreamId, v, t = e.Type, d = System.Text.Json.JsonSerializer.Serialize(e.Data, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)), a = e.ActorId, b = e.OnBehalfOf, at });
                // what the old inline projection wrote for them
                c.Execute("INSERT INTO threads(root_id, channel_id, started_by, agent_chain, slug) VALUES (@root,@ch,@rosa,0,'please-fix')", new { root, ch = w.Channel, rosa = w.Rosa.Id });
                c.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, created_at, position) VALUES (@id,@ch,@root,@a,'reviewer only takes work from Alex.','notice',@at,0)",
                    new { id = Notice, ch = w.Channel, root, a = w.Reviewer.AgentId, at });
            }
            SqliteConnection.ClearAllPools();
            App = new TestApp(existingDb: _path, keyRing: w.App.KeyRingDir);
        }

        public void Dispose()
        {
            App.Dispose(); SqliteConnection.ClearAllPools();
            foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) try { File.Delete(f); } catch { }
        }
    }

    [Fact]
    public async Task Upgrade_RemovesTheNoticeAnOldRefusalWrote()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);

        using var up = new Upgraded(w, root);

        Assert.Equal(0, Count(up.App, "SELECT COUNT(*) FROM posts WHERE id=@id", new { id = Notice }));
    }

    [Fact]
    public async Task Upgrade_RemovesTheThreadAnOldRefusalOpened()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);

        using var up = new Upgraded(w, root);

        Assert.Equal(0, Count(up.App, "SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }));
    }

    [Fact]
    public async Task Upgrade_GivesWhoeverAskedAPrivateLineForAnOldRefusal()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);

        using var up = new Upgraded(w, root);

        await up.App.SettleViews();
        using var c = up.App.Sql();
        Assert.Equal(root, Assert.Single(Refusals.LinesFor(c, w.Rosa.Id, w.Channel)).PostId);
    }

    [Fact]
    public async Task Upgrade_MakesNoRequestForAnOldRefusal()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var root = await RosasPost(w);

        using var up = new Upgraded(w, root);

        await up.App.SettleViews();
        using var c = up.App.Sql();
        Assert.Empty(Refusals.RequestsFor(c, w.Alex.Id));
    }
}
