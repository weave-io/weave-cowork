using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Side conversations (Conversation; side conversations, slice 1): Talk privately on a thread or one of its posts. The person's direct message
/// with the agent gets a message about that thread (made first when there's none), which opens a thread of its own there, and the agent is told
/// which thread and post it is about, not given them. Nobody in the thread sees anything.
/// </summary>
public class SideConversationTests
{
    /// <summary>Rosa's thread in #checkout-app: her post, and Alex's reply in it. Returns the thread and the reply.</summary>
    static async Task<(long Thread, long Reply)> RosasThread(PersonalAgentWorld w)
    {
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart for orders with several discounted lines.")).GetProperty("id").GetInt64();
        var reply = (await w.Alex.Post(w.Channel, "The cart rounds VAT per line; refunds round once on the total.", thread)).GetProperty("id").GetInt64();
        return (thread, reply);
    }

    static Task<HttpResponseMessage> TalkPrivately(Person who, long thread, object body) => who.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations", body);

    static async Task<JsonElement> Talked(Person who, long thread, object body) =>
        await (await TalkPrivately(who, thread, body)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();

    static long DirectWith(TestApp app, long person, long agent) => app.Sql().ExecuteScalar<long>(@"SELECT c.id FROM channels c WHERE c.kind='direct'
        AND (SELECT group_concat(member_id) FROM (SELECT member_id FROM channel_members WHERE channel_id=c.id ORDER BY member_id)) = @both",
        new { both = $"{Math.Min(person, agent)},{Math.Max(person, agent)}" });

    [Fact]
    public async Task TalkPrivately_WithYourOwnAgent_GivesItTheMessage()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);

        await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "In plain words, what changes for customers?" });

        Assert.Contains("In plain words, what changes for customers?", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task TalkPrivately_TellsTheAgentWhichThreadAndPostItIsAbout()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);

        await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "In plain words, what changes for customers?" });

        var text = (await w.Reviewer.NextDelivery()).Text;
        Assert.Contains($" about-thread=\"{thread}\" about-post=\"{reply}\"", text);
    }

    [Fact]
    public async Task TalkPrivately_FromTheThreadsMenu_TellsTheAgentOnlyTheThread()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);

        await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });

        var text = (await w.Reviewer.NextDelivery()).Text;
        Assert.Contains($" about-thread=\"{thread}\"", text);
        Assert.DoesNotContain("about-post=", text);
    }

    [Fact]
    public async Task TalkPrivately_PastesNoneOfTheThreadIntoTheMessage()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);

        await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "What am I missing here?" });

        Assert.DoesNotContain("refunds round once on the total", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task TalkPrivately_OpensAThreadOfItsOwnInYourDirectMessageWithTheAgent()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);

        var r = await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "What am I missing here?" });

        Assert.Equal(r.GetProperty("threadId").GetInt64(), (await w.Reviewer.NextDelivery()).ThreadId);
        Assert.Equal(DirectWith(w.App, w.Alex.Id, w.Reviewer.AgentId), r.GetProperty("channelId").GetInt64());
    }

    [Fact]
    public async Task TalkPrivately_WithNoDirectMessageYet_StartsOne()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);

        var r = await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });

        Assert.True(r.GetProperty("created").GetBoolean());
        Assert.Equal("direct", w.App.Sql().ExecuteScalar<string>("SELECT kind FROM channels WHERE id=@id", new { id = r.GetProperty("channelId").GetInt64() }));
    }

    [Fact]
    public async Task TalkPrivately_WithADirectMessageAlready_UsesIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);
        var dm = (await (await w.Alex.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.Reviewer.AgentId } })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var r = await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });

        Assert.Equal(dm, r.GetProperty("channelId").GetInt64());
    }

    [Fact]
    public async Task TalkPrivately_RecordsWhatTheMessageIsAbout()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);

        var r = await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "What am I missing here?" });

        var about = w.App.Events("MessagePosted").Single(e => e.Data.GetProperty("postId").GetInt64() == r.GetProperty("postId").GetInt64()).Data.GetProperty("about");
        Assert.Equal((thread, reply), (about.GetProperty("threadId").GetInt64(), about.GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task TalkPrivately_RecordsNothingInTheThreadOrItsChannel()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, reply) = await RosasThread(w);
        var before = w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE stream_id IN (@t, @c)", new { t = $"thread-{thread}", c = $"channel-{w.Channel}" });

        await Talked(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = reply, body = "What am I missing here?" });
        await w.Reviewer.NextDelivery();

        Assert.Equal(before, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE stream_id IN (@t, @c)", new { t = $"thread-{thread}", c = $"channel-{w.Channel}" }));
    }

    [Fact]
    public async Task TalkPrivately_WithSomeoneElsesPersonalAgent_IsRefusedWithTheReason()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);

        var r = await TalkPrivately(w.Rosa, thread, new { agentId = w.Reviewer.AgentId, body = "What am I missing here?" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Contains("Alex's agent", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TalkPrivately_AboutAThreadYouCantSee_IsNotFound()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var scout = await FakeRunner.Enrol(w.App, w.Rosa, "scout");
        var leads = await w.Alex.Channel("leads", priv: true);
        var thread = (await w.Alex.Post(leads, "Who covers on-call over the holidays?")).GetProperty("id").GetInt64();

        var r = await TalkPrivately(w.Rosa, thread, new { agentId = scout.AgentId, body = "What's this about?" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task TalkPrivately_AboutAPostFromAnotherThread_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);
        var other = (await w.Rosa.Post(w.Channel, "Lunch is at one.")).GetProperty("id").GetInt64();

        var r = await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, postId = other, body = "What am I missing here?" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task TalkPrivately_WithNothingWritten_IsABadRequest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var (thread, _) = await RosasThread(w);

        var r = await TalkPrivately(w.Alex, thread, new { agentId = w.Reviewer.AgentId, body = "  " });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task TalkPrivately_WithATeamAgent_WorksInTheThreadsProject()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "Refunds come out a cent off the cart.")).GetProperty("id").GetInt64();

        var r = await Talked(w.Sam, thread, new { agentId = w.ResearcherId, body = "What am I missing here?" });

        Assert.Equal(w.ProjectId, w.App.Sql().ExecuteScalar<long?>("SELECT project_id FROM channels WHERE id=@id", new { id = r.GetProperty("channelId").GetInt64() }));
    }
}
