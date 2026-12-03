using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// A post's client id: the id the browser gives a message before it sends it, so that sending it again (the answer was lost, the person
/// pressed "Try again") is the same post, not a second one. The server remembers it for as long as the post (decided 3 December 2026).
/// </summary>
public class PostClientIdTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long Channel, long OtherChannel) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    static async Task<World> CheckoutAppWithAlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new World(app, alex, rosa, await alex.Channel("checkout-app"), await alex.Channel("design"));
    }

    static Task<HttpResponseMessage> Send(Person who, long channel, string body, string clientId, long? thread = null) =>
        who.Http.PostAsJsonAsync($"/api/channels/{channel}/posts", new { body, threadId = thread, clientId });

    static async Task<long> IdOf(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    }

    static int Count(TestApp app, string type)
    {
        using var c = app.Sql();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type=@type", new { type });
    }

    [Fact]
    public async Task Post_SentAgainWithTheSameClientId_ReturnsTheFirstPost()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var first = await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-7f3a"));

        var again = await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-7f3a"));

        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Post_SentAgainWithTheSameClientId_IsRecordedOnce()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-7f3a"));

        await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-7f3a"));

        Assert.Equal(1, Count(w.App, "MessagePosted"));
    }

    [Fact]
    public async Task Post_SentTwiceAtOnceWithTheSameClientId_IsOnePost()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        var both = await Task.WhenAll(Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", "c-race"), Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", "c-race"));

        Assert.Equal(await IdOf(both[0]), await IdOf(both[1]));
    }

    [Fact]
    public async Task Reply_SentAgainWithTheSameClientId_ReturnsTheFirstReply()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var root = await IdOf(await Send(w.Alex, w.Channel, "Cart totals are off by a cent.", "c-root"));
        var first = await IdOf(await Send(w.Rosa, w.Channel, "Only on three-item carts.", "c-reply", root));

        var again = await IdOf(await Send(w.Rosa, w.Channel, "Only on three-item carts.", "c-reply", root));

        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Post_WithAClientIdSomeoneElseUsed_IsANewPost()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var alexs = await IdOf(await Send(w.Alex, w.Channel, "Cart totals are off by a cent.", "c-same"));

        var rosas = await IdOf(await Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", "c-same"));

        Assert.NotEqual(alexs, rosas);
    }

    [Fact]
    public async Task Post_WithAClientIdAlreadyUsedInAnotherChannel_IsRefused()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        await IdOf(await Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", "c-moved"));

        var elsewhere = await Send(w.Rosa, w.OtherChannel, "Cart totals are off by a cent.", "c-moved");

        Assert.Equal(HttpStatusCode.Conflict, elsewhere.StatusCode);
    }

    [Fact]
    public async Task Post_SentAgainAfterItWasDeleted_IsRefusedAsGone()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var first = await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-gone"));
        (await w.Alex.Http.DeleteAsync($"/api/posts/{first}")).EnsureSuccessStatusCode();

        var again = await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-gone");

        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
    }

    [Fact]
    public async Task Post_WithAClientIdLongerThan64Characters_IsRefused()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        var r = await Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", new string('c', 65));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Post_WithAClientId_SaysItsClientId()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        var r = await Send(w.Rosa, w.Channel, "Cart totals are off by a cent.", "c-echo");

        Assert.Equal("c-echo", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("clientId").GetString());
    }

    [Fact]
    public async Task Post_WithoutAClientId_IsANewPostEachTime()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var first = await w.Rosa.Post(w.Channel, "Cart totals are off by a cent.");

        var second = await w.Rosa.Post(w.Channel, "Cart totals are off by a cent.");

        Assert.NotEqual(first.GetProperty("id").GetInt64(), second.GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Mention_SentAgainWithTheSameClientId_DeliversToTheAgentOnce()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await IdOf(await Send(w.Rosa, w.Channel, "@reviewer why is the cart total off by a cent?", "c-ask"));

        await IdOf(await Send(w.Rosa, w.Channel, "@reviewer why is the cart total off by a cent?", "c-ask"));

        Assert.Equal(1, Count(w.App, "MessageDelivered"));
    }

    [Fact]
    public async Task Post_AfterTheProjectionsAreRebuilt_IsStillFoundByItsClientId()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var first = await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-kept"));
        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        var again = await IdOf(await Send(w.Rosa, w.Channel, "Rounding happens per line, not on the total.", "c-kept"));

        Assert.Equal(first, again);
    }
}
