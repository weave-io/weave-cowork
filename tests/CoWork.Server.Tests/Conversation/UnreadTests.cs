using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Unread counts per channel follow what others wrote (people and agents) and what a person has read: reading writes ChannelRead on the
/// reader's own stream, once; a person's own posts never count for them; someone who joins later, or is added to a private channel later,
/// has nothing from before; a deleted post stops counting.
/// </summary>
public class UnreadTests
{
    static async Task<JsonElement> UnreadChannels(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/unread")).GetProperty("channels");
    static async Task<long> UnreadIn(Person p, long channel) => (await UnreadChannels(p)).GetProperty(channel.ToString()).GetInt64();
    static async Task<bool> HasUnreadIn(Person p, long channel) => (await UnreadChannels(p)).TryGetProperty(channel.ToString(), out _);
    static Task<HttpResponseMessage> Read(Person p, long channel) => p.Http.PostAsync($"/api/channels/{channel}/read", null);
    static async Task<JsonElement> MentionsIn(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/unread")).GetProperty("mentionsIn");

    /// <summary>Alex says good morning, then the reviewer story: Alex mentions reviewer, it answers (mentioning Rosa), Rosa replies, it asks,
    /// Alex allows, it answers again.</summary>
    static async Task<PersonalAgentWorld> MorningThenTheReviewerStory()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "Morning everyone");
        await w.TheReviewerStory();
        return w;
    }

    /// <summary>Alex's "Morning", his mention of reviewer and reviewer's answers (its first is two posts); Rosa's own reply isn't hers to read.</summary>
    [Fact]
    public async Task Unread_CountsWhatPeopleAndAgentsWroteInAChannel()
    {
        await using var w = await MorningThenTheReviewerStory();

        var count = await UnreadIn(w.Rosa, w.Channel);

        Assert.True(count >= 3);
    }

    [Fact]
    public async Task Unread_CountsAnotherPersonsPost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Rosa.Post(w.Channel, "yes");
        await w.App.SettleViews();

        Assert.True(await UnreadIn(w.Alex, w.Channel) >= 1);
    }

    [Fact]
    public async Task ReadChannel_Twice_RecordsChannelReadOnceOnTheReadersOwnStream()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "Morning everyone"); await w.App.SettleViews();

        (await Read(w.Rosa, w.Channel)).EnsureSuccessStatusCode();
        (await Read(w.Rosa, w.Channel)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Equal(new[] { ($"person-{w.Rosa.Id}", (long?)w.Rosa.Id) }, c.Query<(string Stream, long? Actor)>("SELECT stream_id, actor_id FROM events WHERE type='ChannelRead'"));
    }

    [Fact]
    public async Task ReadChannel_TakesTheChannelOutOfTheUnreadCounts()
    {
        await using var w = await MorningThenTheReviewerStory();

        (await Read(w.Rosa, w.Channel)).EnsureSuccessStatusCode();

        Assert.False(await HasUnreadIn(w.Rosa, w.Channel));
    }

    [Fact]
    public async Task Unread_DoesNotCountAPersonsOwnPosts()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Alex.Post(w.Channel, "@rosa lunch?");
        await w.Rosa.Post(w.Channel, "yes");
        await w.App.SettleViews();

        Assert.Equal(1, await UnreadIn(w.Rosa, w.Channel));
    }

    /// <summary>Asking for the counts is enough: they are brought up to date first.</summary>
    [Fact]
    public async Task Unread_ForSomeoneWhoJoinedLater_CountsNothingFromBefore()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "Morning everyone");

        var sam = await w.App.Join(w.Alex, "sam", "Sam");

        Assert.Empty((await UnreadChannels(sam)).EnumerateObject());
    }

    [Fact]
    public async Task Unread_ForSomeoneNotInAPrivateChannel_DoesNotCountIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);

        await w.Alex.Post(leads, "private words");
        await w.App.SettleViews();

        Assert.False(await HasUnreadIn(w.Rosa, leads));
    }

    /// <summary>The earlier words weren't written for her.</summary>
    [Fact]
    public async Task Unread_ForSomeoneAddedToAPrivateChannelLater_CountsNothingFromBefore()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        await w.Alex.Post(leads, "private words"); await w.App.SettleViews();

        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.False(await HasUnreadIn(w.Rosa, leads));
    }

    [Fact]
    public async Task Unread_ForSomeoneAddedToAPrivateChannel_CountsWhatIsWrittenAfter()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        await w.Alex.Post(leads, "private words");
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();

        await w.Alex.Post(leads, "welcome Rosa");
        await w.App.SettleViews();

        Assert.Equal(1, await UnreadIn(w.Rosa, leads));
    }

    [Fact]
    public async Task Unread_AfterAPostIsDeleted_StopsCountingIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "Morning everyone");
        var gone = (await w.Alex.Post(w.Channel, "oops")).GetProperty("id").GetInt64();
        await w.App.SettleViews();

        (await w.Alex.Http.DeleteAsync($"/api/posts/{gone}")).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Equal(1, await UnreadIn(w.Rosa, w.Channel));
    }

    [Fact]
    public async Task Unread_CountsAPersonsMentionsPerChannel()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Alex.Post(w.Channel, "@rosa lunch?");
        await w.App.SettleViews();

        Assert.Equal(1, (await MentionsIn(w.Rosa)).GetProperty(w.Channel.ToString()).GetInt64());
    }

    [Fact]
    public async Task ReadChannel_TakesItsMentionsOutOfTheCounts()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Alex.Post(w.Channel, "@rosa lunch?"); await w.App.SettleViews();

        (await Read(w.Rosa, w.Channel)).EnsureSuccessStatusCode();

        Assert.False((await MentionsIn(w.Rosa)).TryGetProperty(w.Channel.ToString(), out _));
    }
}
