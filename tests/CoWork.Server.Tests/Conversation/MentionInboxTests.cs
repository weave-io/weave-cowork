using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// The mentions inbox: a mention of a person, by a person or an agent, lands in their inbox with an excerpt and its channel, and counts as an
/// unread mention until they read the channel; read mentions stay in the inbox. A redacted post's excerpt is "[redacted]"; a deleted
/// channel's mentions leave the inbox.
/// </summary>
public class MentionInboxTests
{
    static async Task<JsonElement> Mentions(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/mentions");
    static async Task<long> UnreadMentions(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/unread")).GetProperty("mentions").GetInt64();

    /// <summary>Alex asks reviewer what the repository does; it answers "It's a checkout app. @rosa I can look at the history too."</summary>
    static async Task<PersonalAgentWorld> ReviewerMentionsRosa()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "It's a checkout app. @rosa I can look at the history too.");
        await w.Reviewer.End(root);
        await w.App.SettleViews();
        return w;
    }

    static async Task<PersonalAgentWorld> ReviewerMentionedRosaAndSheRead()
    {
        var w = await ReviewerMentionsRosa();
        (await w.Rosa.Http.PostAsync($"/api/channels/{w.Channel}/read", null)).EnsureSuccessStatusCode();
        return w;
    }

    [Fact]
    public async Task Mention_ByAnAgent_CountsAsAnUnreadMention()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.Equal(1, await UnreadMentions(w.Rosa));
    }

    [Fact]
    public async Task Mention_ByAnAgent_LandsInTheInboxOnce()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.Single((await Mentions(w.Rosa)).EnumerateArray());
    }

    [Fact]
    public async Task Mention_InTheInbox_ShowsAnExcerptOfThePost()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.Contains("@rosa I can look at the history too.", (await Mentions(w.Rosa))[0].GetProperty("excerpt").GetString());
    }

    [Fact]
    public async Task Mention_InTheInbox_NamesItsChannel()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.Equal("checkout-app", (await Mentions(w.Rosa))[0].GetProperty("channelName").GetString());
    }

    [Fact]
    public async Task Mention_InTheInbox_IsUnreadUntilTheChannelIsRead()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.True((await Mentions(w.Rosa))[0].GetProperty("unread").GetBoolean());
    }

    [Fact]
    public async Task Mentions_OfSomeoneNobodyMentioned_AreEmpty()
    {
        await using var w = await ReviewerMentionsRosa();

        Assert.Empty((await Mentions(w.Alex)).EnumerateArray());
    }

    [Fact]
    public async Task ReadChannel_LeavesNoUnreadMention()
    {
        await using var w = await ReviewerMentionsRosa();

        (await w.Rosa.Http.PostAsync($"/api/channels/{w.Channel}/read", null)).EnsureSuccessStatusCode();

        Assert.Equal(0, await UnreadMentions(w.Rosa));
    }

    [Fact]
    public async Task ReadChannel_MarksItsMentionsInTheInboxRead()
    {
        await using var w = await ReviewerMentionsRosa();

        (await w.Rosa.Http.PostAsync($"/api/channels/{w.Channel}/read", null)).EnsureSuccessStatusCode();

        Assert.False((await Mentions(w.Rosa))[0].GetProperty("unread").GetBoolean());
    }

    [Fact]
    public async Task Mention_ByAPersonAfterReading_CountsOneUnreadMention()
    {
        await using var w = await ReviewerMentionedRosaAndSheRead();

        await w.Alex.Post(w.Channel, "@rosa lunch?");
        await w.App.SettleViews();

        Assert.Equal(1, await UnreadMentions(w.Rosa));
    }

    [Fact]
    public async Task Mention_ByAPersonAfterReading_JoinsTheReadOneInTheInbox()
    {
        await using var w = await ReviewerMentionedRosaAndSheRead();

        await w.Alex.Post(w.Channel, "@rosa lunch?");
        await w.App.SettleViews();

        Assert.Equal(2, (await Mentions(w.Rosa)).GetArrayLength());
    }

    // ---- redacted and deleted ----

    /// <summary>Alex mentions Rosa with a password in the post.</summary>
    static async Task<(PersonalAgentWorld World, long Mention)> AlexMentionsRosaWithAPassword()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var mention = (await w.Alex.Post(w.Channel, "@rosa the password is hunter2")).GetProperty("id").GetInt64();
        await w.App.SettleViews();
        return (w, mention);
    }

    [Fact]
    public async Task Mention_ByAPerson_ShowsTheirWords()
    {
        var (w, _) = await AlexMentionsRosaWithAPassword();
        await using var _w = w;

        Assert.Contains("hunter2", (await Mentions(w.Rosa))[0].GetProperty("excerpt").GetString());
    }

    [Fact]
    public async Task Mention_WhosePostIsRedacted_ShowsRedactedInsteadOfTheWords()
    {
        var (w, mention) = await AlexMentionsRosaWithAPassword();
        await using var _w = w;

        (await w.Alex.Http.PostAsync($"/api/posts/{mention}/redact", null)).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Equal("[redacted]", (await Mentions(w.Rosa))[0].GetProperty("excerpt").GetString());
    }

    [Fact]
    public async Task Mentions_InAChannelThatIsDeleted_LeaveTheInbox()
    {
        var (w, _) = await AlexMentionsRosaWithAPassword();
        await using var _w = w;

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.Channel}")).EnsureSuccessStatusCode();
        await w.App.SettleViews();

        Assert.Empty((await Mentions(w.Rosa)).EnumerateArray());
    }
}
