using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A mention that can't reach its agent (not in the channel's project, not in the channel, no runner yet) is told only to whoever made
/// it, in a private line under their post (no thread opens for it), and the audit says what happened. A name nobody has, or a person's, is just
/// text.</summary>
public class UnreachableMentionTests
{
    sealed record World(ProjectWorld W, FakeRunner Researcher) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Researcher.DisposeAsync(); await W.DisposeAsync(); }
    }

    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members; researcher, Alex's personal
    /// agent, is connected but not in Checkout app.</summary>
    static async Task<World> ResearcherOutsideCheckoutApp()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var researcher = await FakeRunner.Enrol(w.App, w.Alex, "researcher");
        await researcher.Connect();
        return new World(w, researcher);
    }

    static long General(TestApp app) => app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'");
    static async Task<JsonElement[]> Lines(Person who, long channel) => (await Json(await who.Http.GetAsync($"/api/channels/{channel}/private-lines"))).EnumerateArray().ToArray();

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_OpensNoThread()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var post = await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        Assert.False(post.GetProperty("hasThread").GetBoolean());
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_SaysSoInWhoeverAskedsPrivateLine()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        var line = Assert.Single(await Lines(x.W.Rosa, x.W.Channel));
        Assert.Equal(("researcher isn't in Checkout app, so it didn't see this.", "Alex has been asked to add it."), (line.GetProperty("says").GetString(), line.GetProperty("asked").GetString()));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_PostsNothingAsTheAgent()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        Assert.Equal(0, x.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE author_id=@a", new { a = x.Researcher.AgentId }));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_RecordsOnlyThatTheMentionCouldNotReachIt()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        using var c = x.W.App.Sql();
        Assert.Equal(new[] { "MentionUnreachable" }, c.Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"thread-{root}" }));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_RecordsTheProjectAsTheReason()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        using var c = x.W.App.Sql();
        Assert.Equal("project", c.ExecuteScalar<string>("SELECT json_extract(data,'$.reason') FROM events WHERE type='MentionUnreachable'"));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_RecordsItOnBehalfOfWhoeverMentionedIt()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        using var c = x.W.App.Sql();
        Assert.Equal(x.W.Rosa.Id, c.ExecuteScalar<long>("SELECT on_behalf_of FROM events WHERE type='MentionUnreachable'"));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_DeliversNothingToTheAgent()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        Assert.Equal(0, x.Researcher.Delivered.Reader.Count);
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_SaysWhatHappenedInTheAudit()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        await Wait.Until(() => AuditSays(x.W.Alex, "Rosa mentioned researcher (Alex's agent) in #checkout-app. It couldn't take it: it isn't in Checkout app."), "the audit line");
    }

    [Fact]
    public async Task Mention_OutsideAProject_OfAgentsNotInTheChannel_SaysSoForEach()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        await x.W.Rosa.Post(General(x.W.App), "@reviewer and @researcher, a question");

        Assert.Equal(new[] { "researcher isn't in #general, so it didn't see this.", "reviewer isn't in #general, so it didn't see this." },
            (await Lines(x.W.Rosa, General(x.W.App))).Select(r => r.GetProperty("says").GetString()).Order());
    }

    [Fact]
    public async Task Mention_OfAnAgentWithNoRunnerYet_SaysItsOwnerCanConnectOne()
    {
        await using var x = await ResearcherOutsideCheckoutApp();
        var general = General(x.W.App);
        var scribe = (await Json(await x.W.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "scribe", instructions = "Take notes.", harnessCommand = "opencode acp", agentFolder = "/tmp" }))).GetProperty("agentId").GetInt64();
        (await x.W.Alex.Http.PutAsync($"/api/channels/{general}/members/{scribe}", null)).EnsureSuccessStatusCode();

        await x.W.Rosa.Post(general, "@scribe take notes please");

        var line = Assert.Single(await Lines(x.W.Rosa, general));
        Assert.Equal(("scribe has no runner yet, so it can't take work.", "Alex can connect one."), (line.GetProperty("says").GetString(), line.GetProperty("asked").GetString()));
    }

    [Fact]
    public async Task Mention_InAThread_OfAnAgentThatCannotTakeIt_SaysSoUnderThatReply()
    {
        await using var x = await ResearcherOutsideCheckoutApp();
        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        var reply = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher please, and @reviewer too", root));

        await x.W.Reviewer.NextDelivery();
        Assert.Equal(new[] { root, reply }, (await Lines(x.W.Rosa, x.W.Channel)).Select(l => l.GetProperty("postId").GetInt64()));
    }

    [Fact]
    public async Task Mention_InAThread_OfAnAgentThatCanTakeIt_StillReachesItBesideOneThatCannot()
    {
        await using var x = await ResearcherOutsideCheckoutApp();
        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        await x.W.Rosa.Post(x.W.Channel, "@researcher please, and @reviewer too", root);

        Assert.Equal(root, (await x.W.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Mention_OfAPersonOrOfANameNobodyHas_IsJustText()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var post = await x.W.Rosa.Post(x.W.Channel, "thanks @sam and @nobody");

        Assert.False(post.GetProperty("hasThread").GetBoolean());
    }
}
