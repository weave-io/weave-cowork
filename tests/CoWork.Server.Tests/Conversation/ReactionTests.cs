using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Reactions (everyday conversation, slice 1): anyone who can see a post may add an emoji to it and take theirs away. A reaction is a fact in
/// the post's own stream, by whoever reacted; it reaches browsers live. An agent a mention gives the work to reacts 👀 on the post.
/// </summary>
public class ReactionTests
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
    static Task<HttpResponseMessage> React(Person who, long post, string emoji) => who.Http.PutAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(emoji)}", null);
    static Task<HttpResponseMessage> Unreact(Person who, long post, string emoji) => who.Http.DeleteAsync($"/api/posts/{post}/reactions/{Uri.EscapeDataString(emoji)}");

    static async Task<JsonElement> InTheChannel(Person who, long channel, long post) =>
        (await who.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{channel}/posts")).EnumerateArray().Single(p => p.GetProperty("id").GetInt64() == post);

    static string Shown(JsonElement post) => string.Join("; ", post.GetProperty("reactions").EnumerateArray()
        .Select(r => r.GetProperty("emoji").GetString() + " " + string.Join(",", r.GetProperty("memberIds").EnumerateArray().Select(m => m.GetInt64()))));

    [Fact]
    public async Task React_ShowsTheReactionOnThePostWithWhoAddedIt()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");

        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        Assert.Equal($"🎉 {w.Rosa.Id}", Shown(await InTheChannel(w.Alex, w.Channel, checklist)));
    }

    [Fact]
    public async Task React_IsRecordedInThePostsStreamAsTheCallers()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");

        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        var added = w.App.Events("ReactionAdded").Single();
        Assert.Equal(($"channel-{w.Channel}", (long?)w.Rosa.Id, "🎉"), (added.StreamId, added.ActorId, added.Data.GetProperty("emoji").GetString()));
    }

    [Fact]
    public async Task React_OnAReply_IsRecordedInTheThreadsStream()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var root = await Posts(w.Alex, w.Channel, "Refunds round per line");
        var reply = await Posts(w.Rosa, w.Channel, "The cart rounds the total", root);

        (await React(w.Alex, reply, "👍")).EnsureSuccessStatusCode();

        Assert.Equal($"thread-{root}", w.App.Events("ReactionAdded").Single().StreamId);
    }

    [Fact]
    public async Task React_TheSameEmojiTwice_RecordsItOnce()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");
        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        Assert.Single(w.App.Events("ReactionAdded"));
    }

    [Fact]
    public async Task React_TwoPeopleWithTheSameEmoji_ShowsItOnceWithBoth()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");
        (await React(w.Rosa, checklist, "👍")).EnsureSuccessStatusCode();

        (await React(w.Alex, checklist, "👍")).EnsureSuccessStatusCode();

        Assert.Equal($"👍 {w.Rosa.Id},{w.Alex.Id}", Shown(await InTheChannel(w.Rosa, w.Channel, checklist)));
    }

    [Fact]
    public async Task Unreact_TakesTheCallersReactionAway()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");
        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        (await Unreact(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        Assert.Equal("", Shown(await InTheChannel(w.Alex, w.Channel, checklist)));
    }

    [Fact]
    public async Task Unreact_SomeoneElsesReaction_LeavesIt()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");
        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        (await Unreact(w.Alex, checklist, "🎉")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.Events("ReactionRemoved"));
    }

    [Fact]
    public async Task React_InAPrivateChannelTheCallerIsntIn_IsNotFound()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = await Posts(w.Alex, leads, "The Q4 budget for refunds is 40k.");

        var r = await React(w.Rosa, budget, "👀");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("a")]
    [InlineData("👍👍")]
    [InlineData(" ")]
    public async Task React_WithSomethingThatIsntOneEmoji_IsABadRequest(string notAnEmoji)
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");

        var r = await React(w.Rosa, checklist, notAnEmoji);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Theory]
    [InlineData("👍🏽")]
    [InlineData("🇿🇦")]
    [InlineData("❤️")]
    [InlineData("👩‍💻")]
    [InlineData("✅")]
    public void IsEmoji_WithOneEmojiOfAnyShape_IsTrue(string emoji) => Assert.True(Reactions.IsEmoji(emoji));

    [Fact]
    public async Task React_ToAToolCallsRow_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await Posts(w.Alex, w.Channel, "@reviewer hi");
        await w.Reviewer.NextDelivery();
        await w.Reviewer.UsedATool(root);
        long tool; using (var c = w.App.Sql()) tool = c.ExecuteScalar<long>("SELECT id FROM posts WHERE kind='tool'");

        var r = await React(w.Alex, tool, "👍");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task React_ReachesAnotherBrowserLiveWithThePostsReactions()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var checklist = await Posts(w.Alex, w.Channel, "Thursday's release, the checklist");
        await using var hub = w.Alex.Hub();
        var updated = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<JsonElement>("post-updated", p => { if (p.GetProperty("id").GetInt64() == checklist) updated.TrySetResult(p); });
        await hub.StartAsync(); await hub.InvokeAsync("Subscribe", w.Channel);

        (await React(w.Rosa, checklist, "🎉")).EnsureSuccessStatusCode();

        Assert.Equal($"🎉 {w.Rosa.Id}", Shown(await updated.Task.WaitAsync(TimeSpan.FromSeconds(10))));
    }

    [Fact]
    public async Task Mention_ThatGivesTheAgentTheWork_HasTheAgentsEyesOnThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var asked = await Posts(w.Alex, w.Channel, "@reviewer check how refunds round");

        Assert.Equal($"👀 {w.Reviewer.AgentId}", Shown(await InTheChannel(w.Rosa, w.Channel, asked)));
    }

    [Fact]
    public async Task Mention_ThatTheAgentDoesntTake_HasNoReaction()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var design = await w.Alex.Channel("design");                                          // reviewer isn't in #design: the mention can't reach it

        var asked = await Posts(w.Rosa, design, "@reviewer check how refunds round");

        Assert.Equal("", Shown(await InTheChannel(w.Rosa, design, asked)));
    }

    [Fact]
    public async Task ReadChannel_SaysWhoReactedToEachPost()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        var note = (await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{t.W.Channel}/posts")).EnumerateArray().First().GetProperty("id").GetInt64();
        (await React(t.W.Rosa, note, "👍")).EnsureSuccessStatusCode();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { });

        Assert.Contains("Sam: Finance wants partial refunds by January. Our tax step rounds per line.  (reactions: 👍 Rosa)", read);
    }
}
