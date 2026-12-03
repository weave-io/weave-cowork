using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A mention that can't reach its agent (not in the channel's project, not in the channel, no runner yet) says so, as a notice in a
/// new thread or in the thread it was made in, and the audit says what happened. A name nobody has, or a person's, is just text.</summary>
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
    static async Task<JsonElement[]> Replies(Person who, long root) => (await Json(await who.Http.GetAsync($"/api/threads/{root}"))).GetProperty("replies").EnumerateArray().ToArray();

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_StartsAThread()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var post = await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?");

        Assert.True(post.GetProperty("hasThread").GetBoolean());
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_SaysSoInANoticeInTheThread()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        var notice = (await Replies(x.W.Rosa, root))[0];
        Assert.Equal(("notice", "researcher isn't in Checkout app. A lead can add it in the project's settings."), (notice.GetProperty("kind").GetString(), notice.GetProperty("body").GetString()));
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_PostsTheNoticeAsTheAgent()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        Assert.Equal(x.Researcher.AgentId, (await Replies(x.W.Rosa, root))[0].GetProperty("authorId").GetInt64());
    }

    [Fact]
    public async Task Mention_OfAnAgentNotInTheChannelsProject_RecordsThatTheThreadStartedAndTheMentionCouldNotReachIt()
    {
        await using var x = await ResearcherOutsideCheckoutApp();

        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        using var c = x.W.App.Sql();
        Assert.Equal(new[] { "ThreadStarted", "MentionUnreachable" }, c.Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"thread-{root}" }));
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

        var root = Id(await x.W.Rosa.Post(General(x.W.App), "@reviewer and @researcher, a question"));

        Assert.Equal(new[] { "researcher isn't in #general. Whoever manages #general can add it in the channel's settings.", "reviewer isn't in #general. Whoever manages #general can add it in the channel's settings." },
            (await Replies(x.W.Rosa, root)).Select(r => r.GetProperty("body").GetString()).Order());
    }

    [Fact]
    public async Task Mention_OfAnAgentWithNoRunnerYet_SaysItsOwnerCanConnectOne()
    {
        await using var x = await ResearcherOutsideCheckoutApp();
        var general = General(x.W.App);
        var scribe = (await Json(await x.W.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "scribe", instructions = "Take notes.", harnessCommand = "opencode acp", agentFolder = "/tmp" }))).GetProperty("agentId").GetInt64();
        (await x.W.Alex.Http.PutAsync($"/api/channels/{general}/members/{scribe}", null)).EnsureSuccessStatusCode();

        var root = Id(await x.W.Rosa.Post(general, "@scribe take notes please"));

        Assert.Equal("scribe has no runner yet, so it can't take work. Alex can connect one.", (await Replies(x.W.Rosa, root))[0].GetProperty("body").GetString());
    }

    [Fact]
    public async Task Mention_InAThread_OfAnAgentThatCannotTakeIt_SaysSoInThatThread()
    {
        await using var x = await ResearcherOutsideCheckoutApp();
        var root = Id(await x.W.Rosa.Post(x.W.Channel, "@researcher can you look at the refunds?"));

        await x.W.Rosa.Post(x.W.Channel, "@researcher please, and @reviewer too", root);

        await x.W.Reviewer.NextDelivery();
        Assert.Equal(2, (await Replies(x.W.Rosa, root)).Count(r => r.GetProperty("kind").GetString() == "notice"));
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
