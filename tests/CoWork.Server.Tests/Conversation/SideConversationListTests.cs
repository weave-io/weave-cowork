using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Side conversations by person and thread (Conversation; side conversations, slice 3): the tabs beside a thread ("reviewer · only you"), what their
/// banner says, and the Direct messages row's "about …" line. Only the person who started a side conversation sees it.
/// </summary>
public class SideConversationListTests
{
    /// <summary>Rosa's thread in #checkout-app: her post, and Alex's reply in it. Returns the thread and the reply.</summary>
    static async Task<(long Thread, long Reply)> RosasThread(PersonalAgentWorld w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart for orders with several discounted lines.")).GetProperty("id").GetInt64();
        var reply = (await w.Alex.Post(w.Channel, "The cart rounds VAT per line; refunds round once on the total.", thread)).GetProperty("id").GetInt64();
        return (thread, reply);
    }

    static async Task<JsonElement> TalkPrivately(Person who, long thread, object body) =>
        await (await who.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations", body)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    static async Task<JsonElement[]> Beside(Person who, long thread) =>
        (await (await who.Http.GetAsync($"/api/threads/{thread}/side-conversations")).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement[]>())!;

    [Fact]
    public async Task SideConversations_OfAThread_ListTheOneYouStartedBesideIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);
        var talked = await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "In plain words, what changes for customers?" });

        var beside = Assert.Single(await Beside(w.Alex, thread));

        Assert.Equal((talked.GetProperty("threadId").GetInt64(), talked.GetProperty("channelId").GetInt64(), w.Reviewer.AgentId, reply),
            (beside.GetProperty("threadId").GetInt64(), beside.GetProperty("channelId").GetInt64(), beside.GetProperty("agentId").GetInt64(), beside.GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task SideConversations_OfAThread_AreOnlyEverSeenByWhoStartedThem()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);
        await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "In plain words, what changes for customers?" });

        Assert.Empty(await Beside(w.Rosa, thread));
    }

    [Fact]
    public async Task SideConversations_OfAnotherThread_AreNotBesideThisOne()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);
        var other = (await w.Rosa.Post(w.Channel, "Lunch is at one.")).GetProperty("id").GetInt64();
        await TalkPrivately(w.Alex, other, new { agentId = w.Reviewer.AgentId, body = "Where is lunch?" });

        Assert.Empty(await Beside(w.Alex, thread));
    }

    [Fact]
    public async Task SideConversations_OfAThreadYouCantSee_IsNotFound()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var leads = await w.Alex.Channel("leads", priv: true);
        var thread = (await w.Alex.Post(leads, "Who covers on-call over the holidays?")).GetProperty("id").GetInt64();

        var r = await w.Rosa.Http.GetAsync($"/api/threads/{thread}/side-conversations");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task SideConversations_WithYourAgentInTheThreadsChannel_SayItIsInItAndPersonal()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);
        await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "In plain words, what changes for customers?" });

        var beside = Assert.Single(await Beside(w.Alex, thread));

        Assert.Equal((true, true), (beside.GetProperty("agentInChannel").GetBoolean(), beside.GetProperty("personal").GetBoolean()));
    }

    [Fact]
    public async Task SideConversations_AboutAThreadInAChannelTheAgentIsNotIn_SayItIsntInIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var incidents = await w.Alex.Channel("payments-incidents", priv: true);
        var thread = (await w.Alex.Post(incidents, "Refund webhooks are retrying in a loop.")).GetProperty("id").GetInt64();
        await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "Is any customer refunded twice?" });

        var beside = Assert.Single(await Beside(w.Alex, thread));

        Assert.False(beside.GetProperty("agentInChannel").GetBoolean());
    }

    [Fact]
    public async Task SideConversations_UnderDirectMessages_SayWhatTheLatestInEachIsAbout()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);
        var other = (await w.Rosa.Post(w.Channel, "Lunch is at one.")).GetProperty("id").GetInt64();
        await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });
        var latest = await TalkPrivately(w.Alex, other, new { agentId = w.Reviewer.AgentId, body = "Where is lunch?" });

        var rows = (await w.Alex.Http.GetFromJsonAsync<JsonElement[]>("/api/side-conversations"))!;

        var row = Assert.Single(rows);
        Assert.Equal((latest.GetProperty("channelId").GetInt64(), other, "Lunch is at one."),
            (row.GetProperty("channelId").GetInt64(), row.GetProperty("aboutThreadId").GetInt64(), row.GetProperty("aboutTitle").GetString()));
    }

    [Fact]
    public async Task SideConversations_UnderDirectMessages_AreOnlyEverSeenByWhoStartedThem()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);
        await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });

        Assert.Empty((await w.Rosa.Http.GetFromJsonAsync<JsonElement[]>("/api/side-conversations"))!);
    }
}
