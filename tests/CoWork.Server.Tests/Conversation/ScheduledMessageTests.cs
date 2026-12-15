using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Scheduled messages (everyday conversation, slice 8): only its author sees one until it's sent. When its time comes, Send what's due sends
/// it as its author (a mention in it gives the work then), once; if its author can't see the channel any more it isn't sent, and they're told.
/// </summary>
public class ScheduledMessageTests
{
    static long InAnHour() => Db.Now() + 3600_000;
    static Task<HttpResponseMessage> Schedule(Person who, long channel, string body, long sendAt, long? thread = null) =>
        who.Http.PostAsJsonAsync($"/api/channels/{channel}/scheduled", new { body, sendAt, threadId = thread });
    static async Task<string> Scheduled(Person who, long channel, string body, long sendAt) =>
        (await (await Schedule(who, channel, body, sendAt)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
    /// <summary>Its time has come: as if the clock moved on to it.</summary>
    static void Due(TestApp app, string id) { using var c = app.Sql(); c.Execute("UPDATE scheduled_messages SET send_at=@now WHERE id=@id", new { id, now = Db.Now() - 1 }); }
    static Task SendWhatsDue(TestApp app) => app.Services.GetRequiredService<SendWhatsDue>().SendDue();
    static int Posts(TestApp app, string body) => app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE body=@body", new { body });

    sealed record World(TestApp App, Person Alex, Person Rosa, long Channel) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    static async Task<World> CheckoutAppWithAlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new World(app, alex, rosa, await alex.Channel("checkout-app"));
    }

    [Fact]
    public async Task Schedule_IsntPostedBeforeItsTime()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());
        await SendWhatsDue(w.App);

        Assert.Equal(0, Posts(w.App, "Release notes are in the doc"));
    }

    [Fact]
    public async Task Schedule_IsInItsAuthorsLaterOnly()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        var (rosas, alexs) = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/scheduled"), await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/scheduled"));
        Assert.Equal((1, 0), (rosas.GetArrayLength(), alexs.GetArrayLength()));
    }

    [Fact]
    public async Task Due_IsPostedAsItsAuthor()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var id = await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        Due(w.App, id); await SendWhatsDue(w.App);

        Assert.Equal(w.Rosa.Id, w.App.Sql().ExecuteScalar<long>("SELECT author_id FROM posts WHERE body='Release notes are in the doc'"));
    }

    [Fact]
    public async Task Due_SentTwice_IsPostedOnce()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var id = await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());
        Due(w.App, id);

        await Task.WhenAll(SendWhatsDue(w.App), SendWhatsDue(w.App));

        Assert.Equal(1, Posts(w.App, "Release notes are in the doc"));
    }

    [Fact]
    public async Task Due_WithAMention_GivesTheAgentTheWorkThen()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var id = await Scheduled(w.Alex, w.Channel, "@reviewer summarise this week", InAnHour());

        Due(w.App, id); await SendWhatsDue(w.App);

        Assert.Contains("summarise this week", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Due_WhenItsAuthorCantSeeTheChannelAnyMore_IsntSentAndTheyreTold()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();
        var id = await Scheduled(w.Rosa, leads, "The budget is fine", InAnHour());
        (await w.Alex.Http.DeleteAsync($"/api/channels/{leads}/members/{w.Rosa.Id}")).EnsureSuccessStatusCode();

        Due(w.App, id); await SendWhatsDue(w.App);

        var notSent = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/activity")).GetProperty("notSent").EnumerateArray().Single();
        Assert.Equal((0, "you can't see the channel any more"), (Posts(w.App, "The budget is fine"), notSent.GetProperty("why").GetString()));
    }

    [Fact]
    public async Task Cancel_ByItsAuthor_MeansItsNeverSent()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var id = await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        (await w.Rosa.Http.DeleteAsync($"/api/scheduled/{id}")).EnsureSuccessStatusCode();
        Due(w.App, id); await SendWhatsDue(w.App);

        Assert.Equal(0, Posts(w.App, "Release notes are in the doc"));
    }

    [Fact]
    public async Task Cancel_SomeoneElses_IsNotFound()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var id = await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        var r = await w.Alex.Http.DeleteAsync($"/api/scheduled/{id}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task SendNow_PostsItAtOnce()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var id = await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        (await w.Rosa.Http.PostAsync($"/api/scheduled/{id}/send", null)).EnsureSuccessStatusCode();

        Assert.Equal(1, Posts(w.App, "Release notes are in the doc"));
    }

    [Fact]
    public async Task Schedule_ForATimeThatPassed_IsABadRequest()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        var r = await Schedule(w.Rosa, w.Channel, "Too late", Db.Now() - 60_000);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Schedule_IsRecordedInItsAuthorsOwnStream()
    {
        using var w = await CheckoutAppWithAlexAndRosa();

        await Scheduled(w.Rosa, w.Channel, "Release notes are in the doc", InAnHour());

        Assert.Equal($"person-{w.Rosa.Id}", w.App.Events("MessageScheduled").Single().StreamId);
    }
}
