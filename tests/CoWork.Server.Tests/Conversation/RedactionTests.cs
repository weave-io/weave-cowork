using System.Net;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Redacting a post replaces its words with "[redacted]" in the post and in the events that carried them; the fact that it was posted, and
/// that it was redacted, stays. Its author or an admin may redact it, nobody else.
/// </summary>
public class RedactionTests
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

    /// <summary>Alex pastes an api key into #checkout-app by mistake.</summary>
    static async Task<(World World, long Oops)> AlexPostsAnApiKey()
    {
        var w = await CheckoutAppWithAlexAndRosa();
        return (w, (await w.Alex.Post(w.Channel, "an api key sk-123 by mistake")).GetProperty("id").GetInt64());
    }

    static Task<HttpResponseMessage> Redact(Person who, long post) => who.Http.PostAsync($"/api/posts/{post}/redact", null);
    static string MessagePostedFor(TestApp app, long post) { using var c = app.Sql(); return c.ExecuteScalar<string>("SELECT data FROM events WHERE type='MessagePosted' AND json_extract(data,'$.postId')=@post", new { post })!; }

    [Fact]
    public async Task Redact_ReplacesThePostsWords()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        (await Redact(w.Alex, oops)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal("[redacted]", c.ExecuteScalar<string>("SELECT body FROM posts WHERE id=@oops", new { oops }));
    }

    [Fact]
    public async Task Redact_TakesTheWordsOutOfTheMessagePostedEvent()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        (await Redact(w.Alex, oops)).EnsureSuccessStatusCode();

        Assert.DoesNotContain("sk-123", MessagePostedFor(w.App, oops));
    }

    [Fact]
    public async Task Redact_MarksTheMessagePostedEventRedacted()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        (await Redact(w.Alex, oops)).EnsureSuccessStatusCode();

        Assert.Contains("\"redacted\":true", MessagePostedFor(w.App, oops));
    }

    [Fact]
    public async Task Redact_LeavesTheWordsInNoEvent()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        (await Redact(w.Alex, oops)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.DoesNotContain("sk-123", string.Concat(c.Query<string>("SELECT data FROM events")));
    }

    [Fact]
    public async Task Redact_IsRecordedOnce()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        (await Redact(w.Alex, oops)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal(1, c.ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='MessageRedacted'"));
    }

    [Fact]
    public async Task Redact_SomeoneElsesPost_IsForbidden()
    {
        var (w, oops) = await AlexPostsAnApiKey(); using var _ = w;

        var r = await Redact(w.Rosa, oops);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Redact_SomeoneElsesPostByAnAdmin_IsAllowed()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var hers = (await w.Rosa.Post(w.Channel, "hers")).GetProperty("id").GetInt64();

        var r = await Redact(w.Alex, hers);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
