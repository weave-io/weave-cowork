using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Later and pins (everyday conversation, slice 5): a person saves a message, or asks to be reminded about it, for themselves only; a reminder
/// is due once its time has passed and then needs them (Activity, the badge) until they're done with it. Anyone who sees a message may pin it
/// to its channel, and everyone sees the pin.
/// </summary>
public class LaterTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long Channel, long Question) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    /// <summary>Alex and Rosa in #checkout-app, where Alex asked about the card form.</summary>
    static async Task<World> PriyasQuestionInCheckoutApp()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        var q = (await alex.Post(ch, "Has anyone tried the new card form on a small phone?")).GetProperty("id").GetInt64();
        return new World(app, alex, rosa, ch, q);
    }

    static async Task<JsonElement> LaterOf(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/later");
    static async Task<JsonElement> UnreadOf(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/unread");
    static Task<HttpResponseMessage> Remind(Person p, long post, long dueAt) => p.Http.PostAsJsonAsync($"/api/posts/{post}/reminders", new { dueAt });
    static long InAnHour() => Db.Now() + 3600_000;
    static long AMinuteAgo() => Db.Now() - 60_000;

    [Fact]
    public async Task Save_PutsTheMessageInTheirLater()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/saved", null)).EnsureSuccessStatusCode();

        Assert.Equal(w.Question, (await LaterOf(w.Rosa)).GetProperty("saved")[0].GetProperty("post").GetProperty("id").GetInt64());
    }

    [Fact]
    public async Task Save_IsOnlyThatPersons()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/saved", null)).EnsureSuccessStatusCode();

        Assert.Empty((await LaterOf(w.Alex)).GetProperty("saved").EnumerateArray());
    }

    [Fact]
    public async Task Save_IsRecordedInThePersonsOwnStream()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/saved", null)).EnsureSuccessStatusCode();

        Assert.Equal($"person-{w.Rosa.Id}", w.App.Events("MessageSaved").Single().StreamId);
    }

    [Fact]
    public async Task Unsave_TakesItOutOfLater()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/saved", null)).EnsureSuccessStatusCode();

        (await w.Rosa.Http.DeleteAsync($"/api/posts/{w.Question}/saved")).EnsureSuccessStatusCode();

        Assert.Empty((await LaterOf(w.Rosa)).GetProperty("saved").EnumerateArray());
    }

    [Fact]
    public async Task Remind_InAnHour_IsInLaterButNotDueYet()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await Remind(w.Rosa, w.Question, InAnHour())).EnsureSuccessStatusCode();

        var reminder = (await LaterOf(w.Rosa)).GetProperty("reminders").EnumerateArray().Single();
        Assert.Equal((w.Question, false), (reminder.GetProperty("postId").GetInt64(), reminder.GetProperty("due").GetBoolean()));
    }

    [Fact]
    public async Task Remind_NotDueYet_DoesntCountButSaysWhenTheNextOneIs()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        var at = InAnHour();

        (await Remind(w.Rosa, w.Question, at)).EnsureSuccessStatusCode();

        var unread = await UnreadOf(w.Rosa);
        Assert.Equal((0, at), (unread.GetProperty("reminders").GetInt32(), unread.GetProperty("nextReminderAt").GetInt64()));
    }

    [Fact]
    public async Task Remind_OnceDue_CountsAndIsInActivity()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await Remind(w.Rosa, w.Question, AMinuteAgo())).EnsureSuccessStatusCode();

        var activity = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/activity");
        Assert.Equal((1, w.Question), ((await UnreadOf(w.Rosa)).GetProperty("reminders").GetInt32(), activity.GetProperty("reminders")[0].GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task Done_TakesTheReminderAway()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        var id = (await (await Remind(w.Rosa, w.Question, AMinuteAgo())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        (await w.Rosa.Http.PostAsync($"/api/reminders/{id}/done", null)).EnsureSuccessStatusCode();

        Assert.Equal(0, (await UnreadOf(w.Rosa)).GetProperty("reminders").GetInt32());
    }

    [Fact]
    public async Task Move_PutsTheReminderOffUntilLater()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        var id = (await (await Remind(w.Rosa, w.Question, AMinuteAgo())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        (await w.Rosa.Http.PutAsJsonAsync($"/api/reminders/{id}", new { dueAt = InAnHour() })).EnsureSuccessStatusCode();

        Assert.Equal(0, (await UnreadOf(w.Rosa)).GetProperty("reminders").GetInt32());
    }

    [Fact]
    public async Task Cancel_SomeoneElsesReminder_IsNotFound()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        var id = (await (await Remind(w.Rosa, w.Question, InAnHour())).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();

        var r = await w.Alex.Http.DeleteAsync($"/api/reminders/{id}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Remind_AboutAMessageInAChannelTheyCantSee_IsNotFound()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = (await w.Alex.Post(leads, "The Q4 budget is 40k")).GetProperty("id").GetInt64();

        var r = await Remind(w.Rosa, budget, InAnHour());

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Pin_ShowsOnThePostForEveryoneAndInTheChannelsPins()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/pin", null)).EnsureSuccessStatusCode();

        var pins = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Channel}/pins");
        Assert.Equal((w.Question, w.Rosa.Id), (pins[0].GetProperty("id").GetInt64(), pins[0].GetProperty("pinnedBy").GetInt64()));
    }

    [Fact]
    public async Task Pin_IsRecordedInTheChannelsStream()
    {
        using var w = await PriyasQuestionInCheckoutApp();

        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/pin", null)).EnsureSuccessStatusCode();

        Assert.Equal($"channel-{w.Channel}", w.App.Events("MessagePinned").Single().StreamId);
    }

    [Fact]
    public async Task Unpin_TakesItOutOfTheChannelsPins()
    {
        using var w = await PriyasQuestionInCheckoutApp();
        (await w.Rosa.Http.PutAsync($"/api/posts/{w.Question}/pin", null)).EnsureSuccessStatusCode();

        (await w.Alex.Http.DeleteAsync($"/api/posts/{w.Question}/pin")).EnsureSuccessStatusCode();

        Assert.Empty((await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Channel}/pins")).EnumerateArray());
    }
}
