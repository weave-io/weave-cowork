using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// In a thread an agent gets a reply only if the reply mentions it (ideas/agents-answer-when-mentioned, decided 22 December 2026), so people can
/// talk to each other there. A direct message with one agent, a side conversation included, needs no mention. Each mention in a thread tells the
/// agent that it can read the whole thread, how many replies are new since its last turn there, and the post to read after; none are pasted in.
/// </summary>
public class AnswersOnlyWhenMentionedTests
{
    static async Task<long> Posts(Person who, long channel, string body, long? thread = null) => (await who.Post(channel, body, thread)).GetProperty("id").GetInt64();

    static async Task<long> DirectMessage(Person who, params long[] memberIds) =>
        (await (await who.Http.PostAsJsonAsync("/api/direct", new { memberIds })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

    /// <summary>Alex asked reviewer something in #checkout-app and it answered; its turn has ended.</summary>
    static async Task<long> AThreadReviewerAnswered(PersonalAgentWorld w)
    {
        var thread = await Posts(w.Alex, w.Channel, "@reviewer why did order 4471 get a cent too much back?");
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Refunds round once, on the total.");
        await EndTurn(w, thread);
        return thread;
    }

    /// <summary>Rosa and Alex talk to each other in the thread: two replies.</summary>
    static async Task PeopleTalk(PersonalAgentWorld w, long thread)
    {
        await w.Rosa.Post(w.Channel, "Is this what finance complained about?", thread);
        await w.Alex.Post(w.Channel, "I think so. 1:30?", thread);
    }

    static async Task EndTurn(PersonalAgentWorld w, long thread)
    {
        var ended = w.App.Events("TurnEnded").Count;
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == ended + 1, "the turn to end");
    }

    static int RepliesTaken(TestApp app) => app.Events("TaskTookReply").Count;

    // ---- who gets a reply ----

    [Fact]
    public async Task Reply_ThatMentionsNobody_IsGivenToNoAgentInTheThread()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        var before = RepliesTaken(w.App);

        await PeopleTalk(w, thread);

        Assert.Equal(before, RepliesTaken(w.App));
    }

    [Fact]
    public async Task Reply_ThatMentionsNobody_WhileTheAgentWorks_IsNotQueuedForIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await Posts(w.Alex, w.Channel, "@reviewer check the refund paths");
        await w.Reviewer.NextDelivery();

        await PeopleTalk(w, thread);

        var reviewer = (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];
        Assert.Equal(0, reviewer.GetProperty("queued").GetInt32());
    }

    [Fact]
    public async Task Reply_ThatMentionsOneOfTwoAgents_IsGivenOnlyToThatOne()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await using var fixer = await FakeRunner.Enrol(w.App, w.Alex, "fixer");
        await fixer.Connect();
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{fixer.AgentId}", null)).EnsureSuccessStatusCode();
        var thread = await Posts(w.Alex, w.Channel, "@reviewer @fixer order 4471 is a cent off");

        var reply = await Posts(w.Rosa, w.Channel, "@fixer can you fix it?", thread);

        Assert.Equal(new[] { fixer.AgentId }, w.App.Events("TaskTookReply").Where(e => e.Long("postId") == reply).Select(e => e.Long("agentId")));
    }

    [Fact]
    public async Task Edit_ThatAddsTheForgottenMentionToAReply_GivesTheAgentTheReply()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        var reply = await Posts(w.Rosa, w.Channel, "The old way, the same as they were charged.", thread);

        (await w.Rosa.Http.PutAsJsonAsync($"/api/posts/{reply}", new { body = "@reviewer the old way, the same as they were charged." })).EnsureSuccessStatusCode();

        Assert.Contains("the old way, the same as they were charged.", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task ForumPost_AnsweredFirstByAnAgent_NeedsAMentionForTheRepliesAfterIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var forum = (await (await w.Alex.Http.PostAsJsonAsync("/api/channels", new { name = "checkout-questions", kind = "forum", tags = new[] { "refunds" }, answeredBy = w.Reviewer.AgentId }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var question = (await (await w.Rosa.Http.PostAsJsonAsync($"/api/channels/{forum}/posts", new { title = "Why do refunds take three days?", body = "A customer asked.", tags = new[] { "refunds" } }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        await w.Rosa.Post(forum, "Alex, do you know?", question);

        Assert.Equal(new[] { question }, w.App.Events("TaskTookReply").Select(e => e.Long("postId")));
    }

    // ---- a direct message with one agent ----

    [Fact]
    public async Task Reply_InADirectMessageWithOneAgent_IsGivenToItWithoutAMention()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var dm = await DirectMessage(w.Alex, w.Reviewer.AgentId);
        var thread = await Posts(w.Alex, dm, "Which of my pull requests wait for a review?");
        await w.Reviewer.NextDelivery(); await EndTurn(w, thread);

        await w.Alex.Post(dm, "And since when?", thread);

        Assert.Contains(">And since when?</cowork-message>", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_InASideConversation_IsGivenToTheAgentWithoutAMention()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var about = await Posts(w.Rosa, w.Channel, "Refunds come out a cent off the cart.");
        var side = await (await w.Alex.Http.PostAsJsonAsync($"/api/threads/{about}/side-conversations", new { agentId = w.Reviewer.AgentId, body = "What changes for customers?" }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        var thread = side.GetProperty("threadId").GetInt64();
        await w.Reviewer.NextDelivery(); await EndTurn(w, thread);

        await w.Alex.Post(side.GetProperty("channelId").GetInt64(), "In one sentence?", thread);

        Assert.Contains(">In one sentence?</cowork-message>", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_InAGroupMessage_NeedsAMention()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var group = await DirectMessage(w.Alex, w.Rosa.Id, w.Reviewer.AgentId);
        var thread = await Posts(w.Alex, group, "@reviewer which of our tests are slowest?");

        await w.Alex.Post(group, "Rosa, coffee at 1:30?", thread);

        Assert.Equal(new[] { thread }, w.App.Events("TaskTookReply").Select(e => e.Long("postId")));
    }

    // ---- what a mention tells the agent about the thread ----

    [Fact]
    public async Task Mention_InAThread_SaysTheAgentCanReadTheWholeThread()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);

        await w.Rosa.Post(w.Channel, "@reviewer can you fix it?", thread);

        Assert.Contains($"read the whole thread with cowork_read_channel({{ threadId: {thread} }})", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_AfterPeopleTalked_SaysHowManyRepliesAreNewAndThePostToReadAfter()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        await PeopleTalk(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer can you fix it?", thread);

        var text = (await w.Reviewer.NextDelivery()).Text;
        Assert.Contains($"2 replies are new since your last turn here; read only what came after it with cowork_read_channel({{ threadId: {thread}, after: {thread} }})", text);
    }

    [Fact]
    public async Task Mention_AfterPeopleTalked_PastesNoneOfWhatTheySaid()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        await PeopleTalk(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer can you fix it?", thread);

        Assert.DoesNotContain("finance", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_AfterPeopleTalkedDuringItsTurn_CountsThoseReplies()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await Posts(w.Alex, w.Channel, "@reviewer check the refund paths");
        await w.Reviewer.NextDelivery();
        await PeopleTalk(w, thread);
        await w.Reviewer.Say(thread, "They're fine."); await EndTurn(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer and the carts?", thread);

        Assert.Contains(" new-replies=\"2\"", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_RightAfterItsLastTurn_SaysNothingElseIsNew()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);

        await w.Rosa.Post(w.Channel, "@reviewer can you fix it?", thread);

        Assert.Contains("nothing else is new in it since your last turn here", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_InAThreadTheAgentHadNoTurnIn_SaysEveryReplyIsNewToIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await Posts(w.Alex, w.Channel, "Order 4471 got a cent too much back.");
        await PeopleTalk(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer can you find out why?", thread);

        Assert.Contains("2 replies are new to you: you had no turn here before", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_AfterAnEditItWasToldAbout_StillCountsTheRepliesTheEditSaidNothingOf()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        await PeopleTalk(w, thread);
        (await w.Alex.Http.PutAsJsonAsync($"/api/posts/{thread}", new { body = "@reviewer why did order 4472 get a cent too much back?" })).EnsureSuccessStatusCode();
        await w.Reviewer.NextDelivery(); await EndTurn(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer can you fix it?", thread);

        Assert.Contains(" new-replies=\"2\"", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_ByAnotherAgent_SaysHowManyRepliesAreNewToo()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await using var fixer = await FakeRunner.Enrol(w.App, w.Alex, "fixer");
        await fixer.Connect();
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{fixer.AgentId}", null)).EnsureSuccessStatusCode();
        var thread = await AThreadReviewerAnswered(w);
        await PeopleTalk(w, thread);
        await w.Alex.Post(w.Channel, "@fixer please fix it, then have it reviewed", thread);
        await fixer.NextDelivery();

        await fixer.Say(thread, "@reviewer the fix is ready"); await fixer.End(thread);

        Assert.Contains(" new-replies=\"3\"", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_InADirectMessageWithOneAgent_SaysNothingAboutWhatsNew()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var dm = await DirectMessage(w.Alex, w.Reviewer.AgentId);
        var thread = await Posts(w.Alex, dm, "Which of my pull requests wait for a review?");
        await w.Reviewer.NextDelivery(); await EndTurn(w, thread);

        await w.Alex.Post(dm, "And since when?", thread);

        Assert.DoesNotContain("this-thread=", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Thread_SaysWhichPostEachAgentKnowsUpTo()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadReviewerAnswered(w);
        await PeopleTalk(w, thread);

        var reviewer = (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];

        Assert.Equal(thread, reviewer.GetProperty("knowsUpTo").GetInt64());
    }
}
