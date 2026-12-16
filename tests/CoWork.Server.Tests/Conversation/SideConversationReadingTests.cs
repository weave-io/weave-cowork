using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Side conversations (Conversation; side conversations, slice 2): it reads the thread because you can. In a side conversation, the agent may
/// read the thread it is about with cowork_read_channel even in a channel it isn't in, while the person it talks with sees that thread's
/// channel now. That one thread only: no other thread or channel opens up, and it stops when the person can't see it any more.
/// </summary>
public class SideConversationReadingTests
{
    /// <summary>Rosa's thread in #payments-incidents, a private channel she made with Alex in it and not reviewer (Alex's agent); Alex talks
    /// privately with reviewer about it. Returns the incident thread and the side conversation's thread.</summary>
    static async Task<(long Incident, long Side, long Channel)> AlexTalksPrivatelyAboutAnIncident(PersonalAgentWorld w)
    {
        var incidents = await w.Rosa.Channel("payments-incidents", priv: true);
        (await w.Rosa.Http.PutAsync($"/api/channels/{incidents}/members/{w.Alex.Id}", null)).EnsureSuccessStatusCode();
        var incident = (await w.Rosa.Post(incidents, "Card payments fail for orders over 1,000 euros since 09:40.")).GetProperty("id").GetInt64();
        await w.Rosa.Post(incidents, "The payment provider's limit changed overnight.", incident);
        var r = await w.Alex.Http.PostAsJsonAsync($"/api/threads/{incident}/side-conversations",
            new { agentId = w.Reviewer.AgentId, body = "What's the likely cause, from what Rosa found?" });
        r.EnsureSuccessStatusCode();
        await w.Reviewer.NextDelivery();
        return (incident, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("threadId").GetInt64(), incidents);
    }

    static Task<(string Text, bool Error)> ReadFrom(PersonalAgentWorld w, long side, object args) =>
        McpCall.Tool(w.App, w.Reviewer.Token, "cowork_read_channel", args, thread: side);

    [Fact]
    public async Task ReadChannel_OfTheThreadItsSideConversationIsAbout_ReadsItThoughTheAgentIsntInItsChannel()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (incident, side, _) = await AlexTalksPrivatelyAboutAnIncident(w);

        var (read, error) = await ReadFrom(w, side, new { threadId = incident });

        Assert.False(error);
        Assert.Contains("Rosa: The payment provider's limit changed overnight.", read);
    }

    [Fact]
    public async Task ReadChannel_OfTheThreadItsSideConversationIsAbout_AroundAPost_ReadsIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (incident, side, _) = await AlexTalksPrivatelyAboutAnIncident(w);

        var (read, error) = await ReadFrom(w, side, new { threadId = incident, around = new[] { incident } });

        Assert.False(error);
        Assert.Contains($"(post {incident}) Rosa: Card payments fail", read);
    }

    [Fact]
    public async Task ReadChannel_OfTheThreadItsSideConversationIsAbout_AfterThePersonLeftItsChannel_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (incident, side, channel) = await AlexTalksPrivatelyAboutAnIncident(w);
        (await w.Alex.Http.DeleteAsync($"/api/channels/{channel}/members/{w.Alex.Id}")).EnsureSuccessStatusCode();

        var refused = await ReadFrom(w, side, new { threadId = incident });

        Assert.Equal(($"reviewer can't read thread {incident}: it isn't in a channel reviewer takes part in, and Alex, who this side conversation is with, can't see it now.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfAnotherThreadInTheSameChannel_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (_, side, channel) = await AlexTalksPrivatelyAboutAnIncident(w);
        var other = (await w.Rosa.Post(channel, "Refund retries are paused until Monday.")).GetProperty("id").GetInt64();

        var (_, error) = await ReadFrom(w, side, new { threadId = other });

        Assert.True(error);
    }

    [Fact]
    public async Task ReadChannel_OfTheChannelTheThreadIsIn_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (_, side, _) = await AlexTalksPrivatelyAboutAnIncident(w);

        var (_, error) = await ReadFrom(w, side, new { channel = "#payments-incidents" });

        Assert.True(error);
    }

    [Fact]
    public async Task ReadChannel_OfThatThread_FromAThreadThatIsntASideConversation_IsRefused()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (incident, _, _) = await AlexTalksPrivatelyAboutAnIncident(w);
        await w.Alex.Post(w.Channel, "@reviewer is the checkout page slow today?");
        var own = (await w.Reviewer.NextDelivery()).ThreadId;

        var (_, error) = await ReadFrom(w, own, new { threadId = incident });

        Assert.True(error);
    }

    [Fact]
    public async Task ReadChannel_OfTheThreadItsSideConversationIsAbout_IsRecordedAsReadForThePerson()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (incident, side, _) = await AlexTalksPrivatelyAboutAnIncident(w);

        await ReadFrom(w, side, new { threadId = incident });

        var call = w.App.Events("CoworkToolCalled").Last().Data;
        Assert.Equal(w.Alex.Id, call.GetProperty("detail").GetProperty("onBehalfOf").GetInt64());
    }
}
