using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// The post an agent's cite names ("[post 221]"): people's screens ask where it is, who wrote it and when, to show the cite as a link to it. An
/// agent may cite a post the person reading can't see; they get the same answer as for a post that isn't there.
/// </summary>
public class CitedPostTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    static async Task<World> AlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        return new World(app, alex, await app.Join(alex, "rosa", "Rosa"));
    }

    static async Task<long> Posts(Person who, long channel, string body, long? thread = null) => (await who.Post(channel, body, thread)).GetProperty("id").GetInt64();

    [Fact]
    public async Task CitedPost_InAChannelThePersonSees_SaysWhereItIs()
    {
        using var w = await AlexAndRosa();
        var channel = await w.Alex.Channel("checkout-app");
        var thread = await Posts(w.Alex, channel, "What does finance call the October cut-over?");
        var reply = await Posts(w.Alex, channel, "HERON", thread);

        var cited = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/posts/{reply}");

        Assert.Equal((channel, thread), (cited.GetProperty("channelId").GetInt64(), cited.GetProperty("threadId").GetInt64()));
    }

    [Fact]
    public async Task CitedPost_DoesNotSayWhatThePostSays()
    {
        using var w = await AlexAndRosa();
        var post = await Posts(w.Alex, await w.Alex.Channel("checkout-app"), "They call it HERON");

        var cited = await w.Rosa.Http.GetStringAsync($"/api/posts/{post}");

        Assert.DoesNotContain("HERON", cited);
    }

    [Fact]
    public async Task CitedPost_InAPrivateChannelSheIsNotIn_AnswersAsForOneThatIsNotThere()
    {
        using var w = await AlexAndRosa();
        var post = await Posts(w.Alex, await w.Alex.Channel("leads", priv: true), "The Q4 refund budget is 12,000");

        var hidden = await w.Rosa.Http.GetAsync($"/api/posts/{post}");
        var missing = await w.Rosa.Http.GetAsync("/api/posts/999999");

        Assert.Equal((HttpStatusCode.NotFound, await missing.Content.ReadAsStringAsync()), (hidden.StatusCode, await hidden.Content.ReadAsStringAsync()));
    }
}
