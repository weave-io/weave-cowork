using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.EventStore.LegacyDatabase;

namespace CoWork.Server.Tests.EventStore;

/// <summary>A server that had people before the unread view starts with everything read: one UnreadBaselineSet marks where counting begins.</summary>
public class UnreadBaselineTests
{
    sealed record ALegacyServer(LegacyDatabase Db, TestApp App, Person Rosa) : IDisposable
    {
        public void Dispose() { App.Dispose(); Db.Dispose(); }
    }

    /// <summary>The round 1 database upgraded; Rosa (given a sign-in, as it is from before single sign-on) looks; the views have caught up.</summary>
    static async Task<ALegacyServer> ALegacyServerRosaLooksAt()
    {
        var db = ALegacyDatabase();
        var app = new TestApp(existingDb: db.Path);
        var rosa = await SignIn(app, "rosa");
        await app.SettleViews();
        return new ALegacyServer(db, app, rosa);
    }

    [Fact]
    public async Task Upgrade_OfAServerWithPeople_SetsTheUnreadBaselineOnce()
    {
        using var s = await ALegacyServerRosaLooksAt();

        using var c = s.App.Sql();
        Assert.Single(c.Query<long>("SELECT position FROM events WHERE type='UnreadBaselineSet'"));
    }

    [Fact]
    public async Task Unread_OnALegacyServer_CountsNothingFromBefore()
    {
        using var s = await ALegacyServerRosaLooksAt();

        var unread = await s.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/unread");

        Assert.Empty(unread.GetProperty("channels").EnumerateObject());
    }

    [Fact]
    public async Task Unread_OnALegacyServer_CountsNoMentionsFromBefore()
    {
        using var s = await ALegacyServerRosaLooksAt();

        var unread = await s.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/unread");

        Assert.Equal(0, unread.GetProperty("mentions").GetInt64());
    }

    [Fact]
    public async Task Mentions_OnALegacyServer_AnswersAList()
    {
        using var s = await ALegacyServerRosaLooksAt();

        var mentions = await s.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/mentions");

        Assert.True(mentions.GetArrayLength() >= 0);
    }
}
