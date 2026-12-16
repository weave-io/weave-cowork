using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// New since it last read (Conversation; side conversations, slice 4): when an agent reads the thread a side conversation is about, how far it
/// read is recorded in the side conversation's own stream (ThreadReadByAgent), never the thread's. Each later message in the side conversation
/// tells the agent how many replies are new (new-replies), and it reads only those (rule 3: told, not given). Beside the thread, the person sees
/// how many the agent hasn't read, and a line in the side conversation each time it reads.
/// </summary>
public class SideConversationReadTests
{
    /// <summary>Rosa's thread in #checkout-app, and Alex's side conversation with reviewer about it, whose first turn reviewer has ended.
    /// Returns the thread, its last post, and the side conversation's own thread.</summary>
    static async Task<(long Thread, long Last, long Side)> AlexTalksPrivatelyAboutRosasThread(PersonalAgentWorld w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart for orders with several discounted lines.")).GetProperty("id").GetInt64();
        var last = (await w.Alex.Post(w.Channel, "The cart rounds VAT per line; refunds round once on the total.", thread)).GetProperty("id").GetInt64();
        var talked = await (await w.Alex.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations",
            new { agentId = w.Reviewer.AgentId, body = "In plain words, what changes for customers?" })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        var side = talked.GetProperty("threadId").GetInt64();
        await w.Reviewer.NextDelivery();
        return (thread, last, side);
    }

    /// <summary>reviewer reads the thread from the side conversation, as its harness would.</summary>
    static Task<(string Text, bool Error)> ReviewerReads(PersonalAgentWorld w, long side, object args) => McpCall.Tool(w.App, w.Reviewer.Token, "cowork_read_channel", args, side);

    /// <summary>Rosa's three replies in the thread: what moved on while the agent wasn't reading.</summary>
    static async Task<long[]> ThreeMoreReplies(PersonalAgentWorld w, long thread)
    {
        var ids = new List<long>();
        foreach (var said in new[] { "Q3's return was filed with half-up.", "So we need a cut-over date.", "Half-even from 1 October." })
            ids.Add((await w.Rosa.Post(w.Channel, said, thread)).GetProperty("id").GetInt64());
        return ids.ToArray();
    }

    /// <summary>Alex's follow-up in the side conversation, after reviewer's turn ended; returns what reviewer is sent.</summary>
    static async Task<string> FollowUp(PersonalAgentWorld w, long side, string text = "Anything new since? Should I worry about Q3?")
    {
        await w.Reviewer.End(side);
        await w.Alex.Post((await SideChannel(w, side)), text, side);
        return (await w.Reviewer.NextDelivery()).Text;
    }

    static async Task<long> SideChannel(PersonalAgentWorld w, long side) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{side}")).GetProperty("root").GetProperty("channelId").GetInt64();

    static async Task<JsonElement> Beside(Person who, long thread) =>
        (await who.Http.GetFromJsonAsync<JsonElement[]>($"/api/threads/{thread}/side-conversations"))!.Single();

    [Fact]
    public async Task ReadingTheThread_FromASideConversation_RecordsHowFarItReadInTheSideConversation()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);

        await ReviewerReads(w, side, new { threadId = thread });

        var read = Assert.Single(w.App.Events("ThreadReadByAgent"));
        Assert.Equal(($"thread-{side}", w.Reviewer.AgentId, thread, last),
            (read.StreamId, read.Data.GetProperty("agentId").GetInt64(), read.Data.GetProperty("threadId").GetInt64(), read.Data.GetProperty("upTo").GetInt64()));
    }

    [Fact]
    public async Task ReadingTheThread_FromItsOwnThread_RecordsNothing()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer is the rounding change safe?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        await ReviewerReads(w, thread, new { threadId = thread });

        Assert.Empty(w.App.Events("ThreadReadByAgent"));
    }

    [Fact]
    public async Task ReadingTheThreadAgain_WithNothingNew_RecordsNothingMore()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });

        await ReviewerReads(w, side, new { threadId = thread });

        Assert.Single(w.App.Events("ThreadReadByAgent"));
    }

    [Fact]
    public async Task ReadingOnlyAroundAPost_RecordsNothing()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);

        await ReviewerReads(w, side, new { threadId = thread, around = new[] { thread } });

        Assert.Empty(w.App.Events("ThreadReadByAgent"));
    }

    [Fact]
    public async Task AFollowUp_AfterThreeReplies_TellsTheAgentThreeAreNew()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        await ThreeMoreReplies(w, thread);

        var sent = await FollowUp(w, side);

        Assert.Contains($" about-thread=\"{thread}\" new-replies=\"3\"", sent);
    }

    [Fact]
    public async Task AFollowUp_TellsTheAgentHowToReadOnlyTheNewReplies()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        await ThreeMoreReplies(w, thread);

        var sent = await FollowUp(w, side);

        Assert.Contains($"cowork_read_channel({{ threadId: {thread}, after: {last} }})", sent);
    }

    [Fact]
    public async Task AFollowUp_WithNothingNew_TellsTheAgentNoneAreNew()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });

        var sent = await FollowUp(w, side);

        Assert.Contains($" about-thread=\"{thread}\" new-replies=\"0\"", sent);
    }

    [Fact]
    public async Task AFollowUp_BeforeTheAgentHasReadTheThread_SaysWhatItIsAboutWithNoCount()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ThreeMoreReplies(w, thread);

        var sent = await FollowUp(w, side);

        Assert.Contains($" about-thread=\"{thread}\"", sent);
        Assert.DoesNotContain("new-replies", sent);
    }

    [Fact]
    public async Task AFollowUp_PastesNoneOfTheNewReplies()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        await ThreeMoreReplies(w, thread);

        var sent = await FollowUp(w, side);

        Assert.DoesNotContain("cut-over", sent);
    }

    [Fact]
    public async Task ReadingAfterWhereItLastRead_ReadsOnlyTheNewReplies()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        var replies = await ThreeMoreReplies(w, thread);

        var (read, _) = await ReviewerReads(w, side, new { threadId = thread, after = last });

        Assert.Equal(replies, Agents.ReadChannelToolTests.PostsRead(read));
    }

    [Fact]
    public async Task ReadingTheNewReplies_MovesHowFarItRead()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        var replies = await ThreeMoreReplies(w, thread);

        await ReviewerReads(w, side, new { threadId = thread, after = last });

        var read = w.App.Events("ThreadReadByAgent").Last();
        Assert.Equal((replies[^1], 3), (read.Data.GetProperty("upTo").GetInt64(), read.Data.GetProperty("posts").GetInt32()));
    }

    [Fact]
    public async Task SideConversations_BesideTheThread_SayHowManyRepliesTheAgentHasNotRead()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        await ThreeMoreReplies(w, thread);

        var beside = await Beside(w.Alex, thread);

        Assert.Equal(3, beside.GetProperty("newReplies").GetInt32());
    }

    [Fact]
    public async Task SideConversations_BesideTheThread_SayNothingNewBeforeTheAgentHasRead()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ThreeMoreReplies(w, thread);

        var beside = await Beside(w.Alex, thread);

        Assert.Equal(JsonValueKind.Null, beside.GetProperty("newReplies").ValueKind);
    }

    [Fact]
    public async Task SideConversations_BesideTheThread_ListEachTimeTheAgentRead()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, last, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        await ReviewerReads(w, side, new { threadId = thread });
        await ThreeMoreReplies(w, thread);
        await ReviewerReads(w, side, new { threadId = thread, after = last });

        var reads = (await Beside(w.Alex, thread)).GetProperty("reads").EnumerateArray()
            .Select(r => (r.GetProperty("posts").GetInt32(), r.GetProperty("first").GetBoolean())).ToArray();

        Assert.Equal(new[] { (2, true), (3, false) }, reads);
    }
}
