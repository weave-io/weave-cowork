using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Deleting a post hides it from every answer, but the event of what happened stays, and so does the row, hidden. Only its author or an admin
/// may delete it, and a tool call's row isn't a post anyone deletes. A deletion reaches browsers live and on catch-up.
/// </summary>
public class PostDeletionTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long Channel) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    /// <summary>Alex (admin) and Rosa in #checkout-app.</summary>
    static async Task<World> CheckoutAppWithAlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new World(app, alex, rosa, await alex.Channel("checkout-app"));
    }

    static async Task<long> Posts(Person who, long channel, string body, long? thread = null) => (await who.Post(channel, body, thread)).GetProperty("id").GetInt64();
    static Task<HttpResponseMessage> Delete(Person who, long post) => who.Http.DeleteAsync($"/api/posts/{post}");

    [Fact]
    public async Task Delete_HidesThePostFromTheChannel()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh checkout");

        (await Delete(w.Rosa, typo)).EnsureSuccessStatusCode();

        var feed = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Channel}/posts");
        Assert.DoesNotContain(feed.EnumerateArray(), p => p.GetProperty("id").GetInt64() == typo);
    }

    [Fact]
    public async Task Delete_KeepsThePostsRowMarkedDeleted()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh checkout");

        (await Delete(w.Rosa, typo)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE id=@typo AND deleted=1", new { typo }));
    }

    [Fact]
    public async Task Delete_KeepsTheMessagePostedEvent()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh checkout");

        (await Delete(w.Rosa, typo)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='MessagePosted' AND json_extract(data,'$.postId')=@typo", new { typo }));
    }

    [Fact]
    public async Task Delete_SomeoneElsesPost_IsForbidden()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var alexs = await Posts(w.Alex, w.Channel, "mine");

        var r = await Delete(w.Rosa, alexs);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Delete_AToolCallsRow_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        long tool; using (var c = w.App.Sql()) tool = c.ExecuteScalar<long>("SELECT id FROM posts WHERE kind='tool'");

        var r = await Delete(w.Alex, tool);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Delete_APostThatDoesNotExist_IsNotFound()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        var r = await Delete(w.Alex, 99999);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    /// <summary>A reply is in its thread's stream, so deleting it changes the thread (its count of replies).</summary>
    [Fact]
    public async Task Delete_AReply_IsRecordedInItsThreadsStream()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var root = await Posts(w.Alex, w.Channel, "Cart totals are off by a cent.");
        var reply = await Posts(w.Rosa, w.Channel, "a reply", root);

        (await Delete(w.Rosa, reply)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal($"thread-{root}", c.ExecuteScalar<string>("SELECT stream_id FROM events WHERE type='MessageDeleted' ORDER BY position DESC LIMIT 1"));
    }

    // ---- browsers ----

    sealed record ABrowserWatching(World World, HubConnection Hub, TaskCompletionSource<JsonElement> Deleted, long Seen) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Hub.DisposeAsync(); World.Dispose(); }
    }

    /// <summary>Alex's browser is subscribed to #checkout-app and has seen the log up to now.</summary>
    static async Task<ABrowserWatching> AlexsBrowserWatchingTheChannel()
    {
        var w = await CheckoutAppWithAlexAndRosa();
        var hub = w.Alex.Hub(); var deleted = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("post-deleted", p => deleted.TrySetResult(p));
        await hub.StartAsync(); await hub.InvokeAsync("Subscribe", w.Channel);
        return new ABrowserWatching(w, hub, deleted, w.App.Services.GetRequiredService<IEventStore>().Head());
    }

    static async Task<long> RosaPostsAndDeletes(World w)
    {
        var id = await Posts(w.Rosa, w.Channel, "oops");
        (await Delete(w.Rosa, id)).EnsureSuccessStatusCode();
        return id;
    }

    [Fact]
    public async Task Delete_TellsABrowserWatchingTheChannelWhichPost()
    {
        await using var b = await AlexsBrowserWatchingTheChannel();

        var id = await RosaPostsAndDeletes(b.World);

        var live = await b.Deleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((id, b.World.Channel), (live.GetProperty("id").GetInt64(), live.GetProperty("channelId").GetInt64()));
    }

    [Fact]
    public async Task Delete_TellsABrowserThePositionItHappenedAt()
    {
        await using var b = await AlexsBrowserWatchingTheChannel();

        await RosaPostsAndDeletes(b.World);

        var live = await b.Deleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(live.GetProperty("at").GetInt64() > b.Seen);
    }

    [Fact]
    public async Task CatchUp_AfterADeletion_SaysThePostWasDeleted()
    {
        await using var b = await AlexsBrowserWatchingTheChannel();
        var id = await RosaPostsAndDeletes(b.World);

        var r = await b.Hub.InvokeAsync<JsonElement>("CatchUp", b.Seen);

        Assert.Contains(r.GetProperty("messages").EnumerateArray(), m => m.GetProperty("name").GetString() == "post-deleted" && m.GetProperty("payload").GetProperty("id").GetInt64() == id);
    }

    [Fact]
    public async Task CatchUp_AfterADeletion_DoesNotSendTheDeletedPost()
    {
        await using var b = await AlexsBrowserWatchingTheChannel();
        var id = await RosaPostsAndDeletes(b.World);

        var r = await b.Hub.InvokeAsync<JsonElement>("CatchUp", b.Seen);

        Assert.DoesNotContain(r.GetProperty("messages").EnumerateArray(), m => m.GetProperty("name").GetString() == "post-upsert" && m.GetProperty("payload").GetProperty("id").GetInt64() == id);
    }
}
