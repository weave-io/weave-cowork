using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Which side conversation a thread is (Conversation; SideConversations.Of): the one question reading on the person's behalf, recording how far
/// the agent read, and cowork_draft_reply all ask. A side conversation is a thread in a direct message whose opening message is about another
/// thread; it is about that thread, and the person who started it is that message's author.
/// </summary>
public class SideConversationOfTests
{
    /// <summary>Rosa's thread in #checkout-app, and Alex's side conversation with reviewer about it. Returns both threads.</summary>
    static async Task<(long Thread, long Side)> AlexTalksPrivatelyAboutRosasThread(PersonalAgentWorld w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart for orders with several discounted lines.")).GetProperty("id").GetInt64();
        var talked = await (await w.Alex.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations",
            new { agentId = w.Reviewer.AgentId, body = "In plain words, what changes for customers?" })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        await w.Reviewer.NextDelivery();
        return (thread, talked.GetProperty("threadId").GetInt64());
    }

    static async Task<long> SideChannel(PersonalAgentWorld w, long side) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{side}")).GetProperty("root").GetProperty("channelId").GetInt64();

    static SideConversations.Side? Of(PersonalAgentWorld w, long threadId)
    {
        using var c = new SqliteConnection($"Data Source={w.App.DbPath};Pooling=False");
        c.Open();
        return SideConversations.Of(c, threadId);
    }

    [Fact]
    public async Task Of_ASideConversation_IsAboutTheThreadAndStartedByThePersonWhoTalkedPrivately()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, side) = await AlexTalksPrivatelyAboutRosasThread(w);

        var of = Of(w, side);

        Assert.Equal(new SideConversations.Side(thread, w.Alex.Id), of);
    }

    [Fact]
    public async Task Of_TheThreadItIsAbout_IsNone()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await AlexTalksPrivatelyAboutRosasThread(w);

        Assert.Null(Of(w, thread));
    }

    [Fact]
    public async Task Of_ADirectMessageAboutNoThread_IsNone()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var dm = (await (await w.Alex.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.Reviewer.AgentId } }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var message = (await w.Alex.Post(dm, "Which of our tests are slowest?")).GetProperty("id").GetInt64();

        Assert.Null(Of(w, message));
    }

    [Fact]
    public async Task Of_AReplyInASideConversation_IsNone()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (_, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        var reply = (await w.Alex.Post(await SideChannel(w, side), "And for refunds already issued?", side)).GetProperty("id").GetInt64();

        Assert.Null(Of(w, reply));
    }

    [Fact]
    public async Task Of_ASideConversationWhoseOpeningMessageWasDeleted_IsStillOne()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, side) = await AlexTalksPrivatelyAboutRosasThread(w);
        (await w.Alex.Http.DeleteAsync($"/api/posts/{side}")).EnsureSuccessStatusCode();

        Assert.Equal(new SideConversations.Side(thread, w.Alex.Id), Of(w, side));
    }
}
