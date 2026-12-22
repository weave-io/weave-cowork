using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.EventStore.LegacyDatabase;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// The upgrade from tables to events (the importer): a database from the round 1 build, or from before any events, is written down as
/// events and the app answers exactly as before; what was queued stays queued; a turn in flight is interrupted; starting again doesn't
/// import again; and an upgrade that can't reproduce the data changes nothing and refuses to start.
/// </summary>
public class DatabaseUpgradeTests
{
    public static TheoryData<string> ThePeople => new() { "alex", "rosa" };

    sealed record AnUpgradedServer(LegacyDatabase Db, TestApp App) : IDisposable
    {
        public void Dispose() { App.Dispose(); Db.Dispose(); }
    }

    static AnUpgradedServer Upgraded(LegacyDatabase db)
    {
        var app = new TestApp(existingDb: db.Path);
        _ = app.Server;
        return new AnUpgradedServer(db, app);
    }

    static AnUpgradedServer TheRoundOneDatabaseUpgraded() => Upgraded(ALegacyDatabase());

    /// <summary>The upgraded database's server stops; returns how many events it left.</summary>
    static int Stop(AnUpgradedServer s)
    {
        s.App.Dispose();
        using var c = s.Db.Connect();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM events");
    }

    static T Scalar<T>(TestApp app, string sql, object? args = null) { using var c = app.Sql(); return c.ExecuteScalar<T>(sql, args)!; }

    static JsonNode Strip(JsonNode? n)
    {
        switch (n)
        {
            // positions differ by design; what brief 5 added to the answers (projects, a channel's project, a thread agent's workspace, all
            // empty for a database from before projects), brief 7 added (an agent's placement, image and model, a thread's sandbox, who paused it and its usage)
            // and brief 8 added (a thread's summary for the channel list, its title on its post, and whether the caller may rename it), and a post's client id
            // (the id its author's browser sent it with, 3 December 2026), the admins' pool notice and a thread agent's queued posts (brief 1.1)
            // and a team agent's access in a thread (Connections, 13 December 2026), and what a thread agent knows up to (22 December 2026) weren't in the
            // old server's answers
            case JsonObject o: foreach (var k in o.Where(kv => kv.Key is "position" or "at" or "projects" or "projectId" or "placement" or "image" or "model" or "sandbox" or "pausedBy" or "usage" or "threadStatus" or "thread" or "threadTitle" or "canRename" or "canArchive" or "canGoOffTheRecord" or "clientId" or "pools" or "queuedPosts" or "knowsUpTo" or "access" or "turnUsage" or "reactions" or "editedAt" or "pinnedBy" or "tags" or "answeredBy" or "personStatus" or "customEmoji" or "threadAutomation" || kv.Key == "workspace" && kv.Value is null).Select(kv => kv.Key).ToList()) o.Remove(k); foreach (var kv in o.ToList()) Strip(kv.Value); break;
            case JsonArray a: foreach (var x in a) Strip(x); break;
        }
        return n!;
    }

    /// <summary>What the app answers to one person (bootstrap, every text channel's feed and every thread), in the shape the fixture's script wrote it.</summary>
    static async Task<JsonObject> Answers(Person p)
    {
        var boot = await p.Http.GetFromJsonAsync<JsonObject>("/api/bootstrap");
        boot!["server"]!.AsObject().Remove("version");      // which version the server is (Hosting, 14 December 2026) wasn't in the old server's answers
        boot.AsObject().Remove("updates");                   // nor were failing updates (Hosting's Update trouble)
        boot.AsObject().Remove("services");                  // nor were services (Identity, 15 December 2026): callers that aren't members
        boot.AsObject().Remove("automations");               // nor were automations (Automations, 15 December 2026): what they post has them as its author
        boot.AsObject().Remove("libraries");                 // nor were the projects whose library is on (Library, 16 December 2026)
        boot.AsObject().Remove("libraryAuthors");            // nor were libraries as the authors of their filing rounds (Library, 16 December 2026)
        var feeds = new JsonObject(); var threads = new JsonObject();
        foreach (var ch in boot!["channels"]!.AsArray().Where(c => (string?)c!["kind"] == "text"))
        {
            var id = (long)ch!["id"]!;
            var feed = (await p.Http.GetFromJsonAsync<JsonArray>($"/api/channels/{id}/posts"))!;
            foreach (var post in feed.Where(x => (bool)x!["hasThread"]!)) threads[((long)post!["id"]!).ToString()] = await p.Http.GetFromJsonAsync<JsonObject>($"/api/threads/{(long)post["id"]!}");
            feeds[id.ToString()] = feed;
        }
        return (JsonObject)Strip(new JsonObject { ["bootstrap"] = boot, ["feeds"] = feeds, ["threads"] = threads });
    }

    /// <summary>What the round 1 server answered <paramref name="person"/>, in today's names: a member's <c>workspace</c> is its
    /// <c>agentFolder</c> since the words were settled (3 December 2026).</summary>
    static JsonNode AnsweredBefore(string person)
    {
        var before = JsonNode.Parse(File.ReadAllText(Fixture("legacy-main-round1.expected.json")))![person]!;
        foreach (var member in before["bootstrap"]!["members"]!.AsArray().Select(m => m!.AsObject()))
            if (member.Remove("workspace", out var folder)) member["agentFolder"] = folder;
        return Strip(before)!;
    }

    [Theory, MemberData(nameof(ThePeople))]
    public async Task Upgrade_OfARoundOneDatabase_AnswersEachPersonExactlyAsBefore(string person)
    {
        using var s = TheRoundOneDatabaseUpgraded();

        var answers = await Answers(await SignIn(s.App, person));

        Assert.True(JsonNode.DeepEquals(AnsweredBefore(person), answers), $"{person} sees what they saw before the upgrade");
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_StartsTheLogWithServerSetUp()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        using var c = s.App.Sql();
        Assert.Equal("ServerSetUp", c.Query<string>("SELECT type FROM events ORDER BY position LIMIT 1").Single());
    }

    /// <summary>Every event but the unread baseline is marked imported; the baseline is new (round 3: what was written before the unread
    /// view counts as read).</summary>
    [Fact]
    public void Upgrade_OfARoundOneDatabase_MarksEveryEventButTheUnreadBaselineAndTheServersVersionAsImported()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        var notImported = Scalar<int>(s.App, "SELECT COUNT(*) FROM events WHERE json_extract(data,'$.imported') IS NOT 1 AND type NOT IN ('UnreadBaselineSet', 'ServerVersionChanged')");

        Assert.Equal(0, notImported);
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_SetsTheUnreadBaselineOnce()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        Assert.Equal(1, Scalar<int>(s.App, "SELECT COUNT(*) FROM events WHERE type='UnreadBaselineSet'"));
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_WritesTheImportedEventsAtSchemaOne()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        Assert.Equal(1, Scalar<int>(s.App, "SELECT MAX(schema) FROM events WHERE type IN ('ServerSetUp','MessagePosted')"));
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_KeepsTheRoundOneEventsAside()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        Assert.Equal(38, Scalar<int>(s.App, "SELECT COUNT(*) FROM legacy_events"));
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_DropsTheOldDeliveriesTable()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        Assert.Equal(0, Scalar<int>(s.App, "SELECT COUNT(*) FROM sqlite_master WHERE name='legacy_deliveries'"));
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_WritesDownEveryKindOfFactTheTablesHeld()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        using var c = s.App.Sql();
        var types = c.Query<string>("SELECT DISTINCT type FROM events").ToHashSet();
        Assert.Superset(new[] { "PersonJoined", "PersonRemoved", "AgentCreated", "AgentRemoved", "RunnerEnrolled", "EnrolmentCodeIssued", "ChannelCreated", "MemberAdded", "InviteCreated", "InviteUsed", "InviteRevoked",
            "MessagePosted", "ThreadStarted", "AgentJoinedThread", "AgentReplied", "ToolCallStarted", "ToolCallFinished", "PermissionRequested", "PermissionGranted", "MessageDelivered", "TurnStarted", "TurnEnded" }.ToHashSet(), types);
    }

    /// <summary>What was queued is still queued: three messages to sleeper, none lost.</summary>
    [Fact]
    public void Upgrade_OfARoundOneDatabase_KeepsTheThreeMessagesQueuedForAnOfflineAgent()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        using var c = s.App.Sql();
        var queued = c.Query<Deliveries.Row>(Deliveries.Queued, new { agentId = c.ExecuteScalar<long>("SELECT id FROM members WHERE handle='sleeper'") }).ToList();
        Assert.Equal(3, queued.Count);
    }

    [Fact]
    public void Upgrade_OfARoundOneDatabase_KeepsTheQueuedMessagesText()
    {
        using var s = TheRoundOneDatabaseUpgraded();

        using var c = s.App.Sql();
        var queued = c.Query<Deliveries.Row>(Deliveries.Queued, new { agentId = c.ExecuteScalar<long>("SELECT id FROM members WHERE handle='sleeper'") }).ToList();
        Assert.Contains(queued, q => q.Text.Contains("are you there?"));
    }

    [Fact]
    public async Task Post_AfterTheUpgrade_DoesNotReuseAnId()
    {
        using var s = TheRoundOneDatabaseUpgraded();
        var alex = await SignIn(s.App, "alex");
        var ch = Scalar<long>(s.App, "SELECT id FROM channels WHERE name='checkout-app'");

        var next = (await (await alex.Http.PostAsJsonAsync($"/api/channels/{ch}/posts", new { body = "after the upgrade" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        Assert.True(next > Scalar<long>(s.App, "SELECT MAX(id) FROM posts WHERE id<>@next", new { next }));
    }

    /// <summary>A rebuild from the imported events gives the same tables (it is what the upgrade checked against the old tables).</summary>
    [Fact]
    public void RebuildProjections_AfterTheUpgrade_GivesTheSameTables()
    {
        using var s = TheRoundOneDatabaseUpgraded();
        var before = ServerSnapshot.Tables(s.Db.Path);

        s.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, ServerSnapshot.Tables(s.Db.Path));
    }

    [Fact]
    public void Start_AfterTheUpgrade_DoesNotSetTheServerUpAgain()
    {
        using var s = TheRoundOneDatabaseUpgraded(); Stop(s);

        using var again = Upgraded(s.Db);

        Assert.Equal(1, Scalar<int>(again.App, "SELECT COUNT(*) FROM events WHERE type='ServerSetUp'"));
    }

    /// <summary>At most what startup itself records.</summary>
    [Fact]
    public void Start_AfterTheUpgrade_DoesNotImportAgain()
    {
        using var s = TheRoundOneDatabaseUpgraded(); var events = Stop(s);

        using var again = Upgraded(s.Db);

        Assert.True(Scalar<int>(again.App, "SELECT COUNT(*) FROM events") <= events + 1);
    }

    [Fact]
    public void Start_AfterTheUpgrade_LeavesTheRoundOneEventsAsideAsTheyWere()
    {
        using var s = TheRoundOneDatabaseUpgraded(); Stop(s);

        using var again = Upgraded(s.Db);

        Assert.Equal(38, Scalar<int>(again.App, "SELECT COUNT(*) FROM legacy_events"));
    }

    static AnUpgradedServer ADatabaseFromBeforeAnyEventsUpgraded() =>
        Upgraded(ALegacyDatabaseWhere(c => { c.Execute("DELETE FROM events"); c.Execute("UPDATE posts SET position=0"); }));

    [Theory, MemberData(nameof(ThePeople))]
    public async Task Upgrade_OfADatabaseFromBeforeAnyEvents_AnswersEachPersonExactlyAsBefore(string person)
    {
        using var s = ADatabaseFromBeforeAnyEventsUpgraded();

        var answers = await Answers(await SignIn(s.App, person));

        Assert.True(JsonNode.DeepEquals(AnsweredBefore(person), answers), $"{person} sees what they saw before the upgrade");
    }

    [Fact]
    public void Upgrade_OfADatabaseFromBeforeAnyEvents_HasNoOldEventsToKeepAside()
    {
        using var s = ADatabaseFromBeforeAnyEventsUpgraded();

        Assert.Equal(0, Scalar<int>(s.App, "SELECT COUNT(*) FROM sqlite_master WHERE name='legacy_events'"));
    }

    [Fact]
    public void Upgrade_OfADatabaseFromBeforeAnyEvents_WritesTheTablesDownAsEvents()
    {
        using var s = ADatabaseFromBeforeAnyEventsUpgraded();

        Assert.True(Scalar<int>(s.App, "SELECT COUNT(*) FROM events") > 50);
    }

    /// <summary>Delivery 3 was sent and its turn never ended (in flight); delivery 1 had failed.</summary>
    static AnUpgradedServer ADatabaseWithATurnInFlightAndAFailedOneUpgraded() =>
        Upgraded(ALegacyDatabaseWhere(c => c.Execute("UPDATE deliveries SET status='sent' WHERE id=3; UPDATE deliveries SET status='failed' WHERE id=1")));

    /// <summary>The failed one (imported) and the one in flight (startup recovery).</summary>
    [Fact]
    public void Upgrade_WithATurnInFlightAndAFailedOne_InterruptsBoth()
    {
        using var s = ADatabaseWithATurnInFlightAndAFailedOneUpgraded();

        Assert.Equal(2, Scalar<int>(s.App, "SELECT COUNT(*) FROM events WHERE type='TurnInterrupted'"));
    }

    [Fact]
    public void Upgrade_WithATurnInFlight_LeavesNoOpenTurn()
    {
        using var s = ADatabaseWithATurnInFlightAndAFailedOneUpgraded();

        Assert.Equal(0, Scalar<int>(s.App, "SELECT COUNT(*) FROM open_turns"));
    }

    [Fact]
    public void Upgrade_WithATurnInFlight_SaysInItsThreadTheServerRestarted()
    {
        using var s = ADatabaseWithATurnInFlightAndAFailedOneUpgraded();

        Assert.Contains("restarted", Scalar<string>(s.App, "SELECT body FROM posts WHERE kind='notice' ORDER BY id DESC LIMIT 1"));
    }

    /// <summary>A post of a kind the events can't say: the upgrade can't reproduce the data.</summary>
    static LegacyDatabase ADatabaseTheUpgradeCannotReproduce() =>
        ALegacyDatabaseWhere(c => c.Execute("INSERT INTO posts(channel_id, thread_id, author_id, body, kind, created_at) VALUES (2, NULL, 1, 'from the future', 'hologram', 1)"));

    static void TryToStart(LegacyDatabase db) { using var app = new TestApp(existingDb: db.Path); _ = app.Server; }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_RefusesToStartAndSaysWhy()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        var e = Record.Exception(() => TryToStart(db));

        Assert.Contains("could not reproduce your data", e?.ToString());
    }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_LeavesTheRoundOneEventsWhereTheyWere()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        Record.Exception(() => TryToStart(db));

        using var c = db.Connect();
        Assert.Equal(38, c.ExecuteScalar<int>("SELECT COUNT(*) FROM events"));
    }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_WritesNoServerSetUp()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        Record.Exception(() => TryToStart(db));

        using var c = db.Connect();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='ServerSetUp'"));
    }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_KeepsEveryMember()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        Record.Exception(() => TryToStart(db));

        using var c = db.Connect();
        Assert.Equal(7, c.ExecuteScalar<int>("SELECT COUNT(*) FROM members"));
    }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_KeepsThePostItCouldNotReproduce()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        Record.Exception(() => TryToStart(db));

        using var c = db.Connect();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='hologram'"));
    }

    [Fact]
    public void Upgrade_ThatCannotReproduceTheData_KeepsTheOldDeliveriesTable()
    {
        using var db = ADatabaseTheUpgradeCannotReproduce();

        Record.Exception(() => TryToStart(db));

        using var c = db.Connect();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE name='legacy_deliveries'"));
    }
}
