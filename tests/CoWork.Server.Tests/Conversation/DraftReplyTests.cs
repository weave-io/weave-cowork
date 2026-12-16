using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// A draft reply (Conversation; side conversations, slice 5): in a side conversation, an agent writes a reply for the person's reply box in the
/// thread it's about, with cowork_draft_reply. ReplyDrafted is in the person's own stream; only they see the draft, and only they can post it,
/// as themselves. The agent never posts in the thread from a side conversation.
/// </summary>
public class DraftReplyTests
{
    const string Draft = "Cut-over by order date or refund date? A September order refunded in October should round the way it was charged.";

    /// <summary>Rosa's thread in #checkout-app; Alex talks privately with reviewer (Alex's agent) about it, and reviewer's turn in that side
    /// conversation is open.</summary>
    sealed record SideConversation(PersonalAgentWorld W, long Thread, long Side) : IAsyncDisposable
    {
        public static async Task<SideConversation> AlexTalksToReviewer(Func<PersonalAgentWorld, Task<long>>? channel = null)
        {
            var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
            var ch = channel is null ? w.Channel : await channel(w);
            var thread = (await w.Rosa.Post(ch, "Refunds come out a cent off the cart for orders with several discounted lines.")).GetProperty("id").GetInt64();
            var r = await (await w.Alex.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations", new { agentId = w.Reviewer.AgentId, body = "Draft me a reply that raises the cut-over." }))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
            await w.Reviewer.NextDelivery();
            return new SideConversation(w, thread, r.GetProperty("threadId").GetInt64());
        }

        public Task<(string Text, bool Error)> DraftReply(string text) => McpCall.Tool(W.App, W.Reviewer.Token, "cowork_draft_reply", new { text }, Side);

        public async Task<JsonElement[]> DraftsFor(Person who, long thread) =>
            (await who.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}/drafts")).EnumerateArray().ToArray();

        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    [Fact]
    public async Task DraftReply_InASideConversation_IsRecordedInThePersonsStreamByTheAgent()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        await s.DraftReply(Draft);

        var drafted = s.W.App.Events("ReplyDrafted").Single();
        Assert.Equal(($"person-{s.W.Alex.Id}", (long?)s.W.Reviewer.AgentId), (drafted.StreamId, drafted.ActorId));
    }

    [Fact]
    public async Task DraftReply_IsForTheThreadTheSideConversationIsAbout()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        await s.DraftReply(Draft);

        var draft = (await s.DraftsFor(s.W.Alex, s.Thread)).Single();
        Assert.Equal((Draft, s.W.Reviewer.AgentId, s.Side), (draft.GetProperty("text").GetString(), draft.GetProperty("agentId").GetInt64(), draft.GetProperty("sideThreadId").GetInt64()));
    }

    [Fact]
    public async Task DraftReply_ShowsInTheSideConversation()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        await s.DraftReply(Draft);

        var draft = (await s.DraftsFor(s.W.Alex, s.Side)).Single();
        Assert.Equal((Draft, s.Thread), (draft.GetProperty("text").GetString(), draft.GetProperty("threadId").GetInt64()));
    }

    [Fact]
    public async Task DraftReply_TellsTheAgentItIsInThePersonsReplyBoxNotPosted()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        var (text, error) = await s.DraftReply(Draft);

        Assert.False(error);
        Assert.Contains("Nothing was posted", text);
    }

    [Fact]
    public async Task DraftReply_PostsNothingInTheThread()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();
        var before = s.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE stream_id IN (@t, @c)", new { t = $"thread-{s.Thread}", c = $"channel-{s.W.Channel}" });

        await s.DraftReply(Draft);

        Assert.Equal(before, s.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE stream_id IN (@t, @c)", new { t = $"thread-{s.Thread}", c = $"channel-{s.W.Channel}" }));
    }

    [Fact]
    public async Task Drafts_OfSomeoneElse_AreNotYours()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        await s.DraftReply(Draft);

        Assert.Empty(await s.DraftsFor(s.W.Rosa, s.Thread));
    }

    [Fact]
    public async Task DraftReply_ANewerOne_KeepsTheOlderOneTooNewestLast()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();
        await s.DraftReply("By order date or refund date?");

        await s.DraftReply(Draft);

        Assert.Equal(new[] { "By order date or refund date?", Draft }, (await s.DraftsFor(s.W.Alex, s.Thread)).Select(d => d.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Drafts_SayWhereTheReplyWouldGo()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        await s.DraftReply(Draft);

        var draft = (await s.DraftsFor(s.W.Alex, s.Side)).Single();
        Assert.Equal((s.W.Channel, "checkout-app", true), (draft.GetProperty("channelId").GetInt64(), draft.GetProperty("channel").GetString(), draft.GetProperty("canReply").GetBoolean()));
    }

    [Fact]
    public async Task Drafts_NameTheThreadByItsTitle()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();
        await s.W.Rosa.Post(s.W.Channel, "Order 4471 paid 47.83 and got 47.84 back.", s.Thread);
        (await s.W.Rosa.Http.PutAsJsonAsync($"/api/threads/{s.Thread}/title", new { title = "Refunds round VAT differently from the cart" })).EnsureSuccessStatusCode();

        await s.DraftReply(Draft);

        Assert.Equal("Refunds round VAT differently from the cart", (await s.DraftsFor(s.W.Alex, s.Side)).Single().GetProperty("threadTitle").GetString());
    }

    [Fact]
    public async Task Drafts_ForAThreadThePersonNoLongerSees_SayTheyCantReplyAndNameNothing()
    {
        long leads = 0;
        await using var s = await SideConversation.AlexTalksToReviewer(async w =>
        {
            leads = await w.Rosa.Channel("leads", priv: true);
            (await w.Rosa.Http.PutAsync($"/api/channels/{leads}/members/{w.Alex.Id}", null)).EnsureSuccessStatusCode();
            return leads;
        });
        await s.DraftReply(Draft);

        (await s.W.Rosa.Http.DeleteAsync($"/api/channels/{leads}/members/{s.W.Alex.Id}")).EnsureSuccessStatusCode();

        var draft = (await s.DraftsFor(s.W.Alex, s.Side)).Single();
        Assert.Equal((false, JsonValueKind.Null, JsonValueKind.Null), (draft.GetProperty("canReply").GetBoolean(), draft.GetProperty("threadTitle").ValueKind, draft.GetProperty("channel").ValueKind));
    }

    [Fact]
    public async Task DraftReply_WithNoText_IsRefused()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        var (_, error) = await s.DraftReply("   ");

        Assert.True(error);
    }

    [Fact]
    public async Task DraftReply_OutsideASideConversation_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer why do refunds come out a cent off?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        var refused = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_draft_reply", new { text = Draft }, thread);

        Assert.Equal(("cowork_draft_reply works only in a side conversation: a private conversation with someone about a thread. Here, answer in the thread.", true), refused);
    }

    [Fact]
    public async Task DraftReply_WhenThePersonCantSeeTheThreadAnyMore_IsRefused()
    {
        long leads = 0;
        await using var s = await SideConversation.AlexTalksToReviewer(async w =>
        {
            leads = await w.Rosa.Channel("leads", priv: true);
            (await w.Rosa.Http.PutAsync($"/api/channels/{leads}/members/{w.Alex.Id}", null)).EnsureSuccessStatusCode();
            return leads;
        });
        (await s.W.Rosa.Http.DeleteAsync($"/api/channels/{leads}/members/{s.W.Alex.Id}")).EnsureSuccessStatusCode();

        var (_, error) = await s.DraftReply(Draft);

        Assert.True(error);
    }

    [Fact]
    public async Task ToolsList_InASideConversation_OffersDraftReply()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        var (_, body) = await McpCall.Send(s.W.App, s.W.Reviewer.Token, "tools/list", thread: s.Side);

        Assert.Contains("cowork_draft_reply", body!["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]));
    }

    [Fact]
    public async Task ToolsList_InASideConversationWhoseOpeningMessageWasDeleted_StillOffersDraftReply()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();
        (await s.W.Alex.Http.DeleteAsync($"/api/posts/{s.Side}")).EnsureSuccessStatusCode();

        var (_, body) = await McpCall.Send(s.W.App, s.W.Reviewer.Token, "tools/list", thread: s.Side);

        Assert.Contains("cowork_draft_reply", body!["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]));
    }

    [Fact]
    public async Task ToolsList_InAnOrdinaryThread_LeavesDraftReplyOut()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer why do refunds come out a cent off?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        var (_, body) = await McpCall.Send(w.App, w.Reviewer.Token, "tools/list", thread: thread);

        Assert.DoesNotContain("cowork_draft_reply", body!["result"]!["tools"]!.AsArray().Select(t => (string?)t!["name"]));
    }

    [Fact]
    public async Task Initialize_InASideConversation_InstructionsSayARequestedReplyIsADraft()
    {
        await using var s = await SideConversation.AlexTalksToReviewer();

        var (_, body) = await McpCall.Send(s.W.App, s.W.Reviewer.Token, "initialize", new { protocolVersion = "2025-06-18" }, s.Side);

        Assert.Contains("write it with cowork_draft_reply({ text })", (string?)body!["result"]!["instructions"]);
    }

    [Fact]
    public async Task Initialize_InAnOrdinaryThread_InstructionsLeaveDraftReplyOut()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer why do refunds come out a cent off?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        var (_, body) = await McpCall.Send(w.App, w.Reviewer.Token, "initialize", new { protocolVersion = "2025-06-18" }, thread);

        Assert.DoesNotContain("cowork_draft_reply", (string?)body!["result"]!["instructions"]);
    }

    [Fact]
    public async Task Wrap_OfASideConversationsMessage_SaysItCanDraftAReply()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart.")).GetProperty("id").GetInt64();

        await w.Alex.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations", new { agentId = w.Reviewer.AgentId, body = "What am I missing?" });

        Assert.Contains("cowork_draft_reply", (await w.Reviewer.NextDelivery()).Text);
    }
}
