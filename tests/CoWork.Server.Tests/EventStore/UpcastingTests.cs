using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// Upcasting: an event written in an older shape is converted to the current one when it is read; what is stored stays as it was written,
/// and new events are written in the current shape.
/// </summary>
public class UpcastingTests
{
    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    /// <summary>A server holding a ChannelDeleted as round 1 wrote it: only the id, at schema 1.</summary>
    static TestApp AServerWithAnOldChannelDeleted()
    {
        var app = new TestApp();
        using var c = app.Sql();
        c.Execute("INSERT INTO events(stream_id, version, type, schema, data, occurred_at) VALUES ('channel-77', 1, 'ChannelDeleted', 1, '{\"channelId\":77}', 1)");
        return app;
    }

    /// <summary>Alex deletes the channel #old; returns its id.</summary>
    static async Task<long> AlexDeletesAChannel(TestApp app)
    {
        var alex = await app.Setup();
        var ch = await alex.Channel("old");
        (await alex.Http.DeleteAsync($"/api/channels/{ch}")).EnsureSuccessStatusCode();
        return ch;
    }

    [Fact]
    public void ReadStream_AnOldChannelDeleted_IsReadInTheCurrentSchema()
    {
        using var app = AServerWithAnOldChannelDeleted();

        var old = StoreOf(app).ReadStream("channel-77").Single();

        Assert.Equal(2, old.Schema);
    }

    [Fact]
    public void ReadStream_AnOldChannelDeleted_KeepsItsChannelId()
    {
        using var app = AServerWithAnOldChannelDeleted();

        var old = StoreOf(app).ReadStream("channel-77").Single();

        Assert.Equal(77, old.Long("channelId"));
    }

    /// <summary>The step from schema 1 to 2: older events have no name.</summary>
    [Fact]
    public void ReadStream_AnOldChannelDeleted_HasNoName()
    {
        using var app = AServerWithAnOldChannelDeleted();

        var old = StoreOf(app).ReadStream("channel-77").Single();

        Assert.Equal(JsonValueKind.Null, old.Data.GetProperty("name").ValueKind);
    }

    [Fact]
    public void ReadStream_AnOldChannelDeleted_LeavesTheStoredEventAsItWasWritten()
    {
        using var app = AServerWithAnOldChannelDeleted();

        StoreOf(app).ReadStream("channel-77").Single();

        using var c = app.Sql();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT schema FROM events WHERE stream_id='channel-77'"));
    }

    [Fact]
    public async Task DeleteChannel_RecordsChannelDeletedInTheCurrentShapeWithItsName()
    {
        using var app = new TestApp();

        var ch = await AlexDeletesAChannel(app);

        var fresh = StoreOf(app).ReadStream($"channel-{ch}").Last();
        Assert.Equal(("ChannelDeleted", 2, "old"), (fresh.Type, fresh.Schema, fresh.Str("name")));
    }

    [Fact]
    public async Task DeleteChannel_StoresChannelDeletedAtTheCurrentSchema()
    {
        using var app = new TestApp();

        var ch = await AlexDeletesAChannel(app);

        using var c = app.Sql();
        Assert.Equal(2, c.ExecuteScalar<int>("SELECT schema FROM events WHERE stream_id=@s AND type='ChannelDeleted'", new { s = $"channel-{ch}" }));
    }

    [Fact]
    public void ToCurrent_AnEventTypeNobodyChanged_PassesThroughUntouched()
    {
        var data = JsonDocument.Parse("{\"body\":\"x\"}").RootElement;

        var current = Upcasting.ToCurrent("MessagePosted", 1, data);

        Assert.Equal((1, "x"), (current.Schema, current.Data.GetProperty("body").GetString()));
    }
}
