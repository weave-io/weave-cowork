using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>Resolving a thread (cowork_resolve_thread): the outcome shows on the post, in the thread and in search; a new message opens it
/// again, and so does Reopen.</summary>
public class ResolveThreadTests
{
    static (string Body, long Author) OutcomePost(TestApp app) =>
        app.Sql().QueryFirst<(string Body, long Author)>("SELECT body, author_id FROM posts WHERE kind='outcome'");

    [Fact]
    public async Task ResolveTool_TellsTheAgentTheThreadIsDoneAndWhereTheOutcomeShows()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var resolved = await McpCall.Tool(t.W.App, t.Token, "cowork_resolve_thread", new { title = "What finance wants", summary = "- Partial refunds by January." });

        Assert.Equal(($"Thread {t.Thread} is done: \"What finance wants\". The outcome shows on the post, in the thread and in search.", false), resolved);
    }

    [Fact]
    public async Task Resolve_PostsTheOutcomeAsTheAgent()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await t.Resolve();

        Assert.Equal(("What finance wants", t.W.ResearcherId), OutcomePost(t.W.App));
    }

    [Fact]
    public async Task Outcome_IsDoneWithNoAsksForWhoStartedTheThread()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await t.Resolve();

        var meta = ThreadStatusReader.Outcome(t.W.App, t.Thread);
        Assert.Equal(("done", 0, t.W.Rosa.Id), (meta.GetProperty("state").GetString(), meta.GetProperty("asks").GetInt32(), meta.GetProperty("startedBy").GetInt64()));
    }

    [Fact]
    public async Task Outcome_OfATeamAgent_ShowsItsBranchOnTheSandboxsVolume()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await t.Resolve();

        var branch = ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("branch");
        Assert.Equal(("volume", "pool-01"), (branch.GetProperty("state").GetString(), branch.GetProperty("host").GetString()));
    }

    [Fact]
    public async Task Outcome_SaysHowLongTheThreadTook()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await t.Resolve();

        Assert.True(ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("elapsedMs").GetInt64() >= 0);
    }

    [Fact]
    public async Task Feed_AfterResolve_ShowsTheThreadDoneWithItsOutcome()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await t.Resolve();

        var feed = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement[]>($"/api/channels/{t.W.Channel}/posts");
        var status = ThreadStatusReader.Of(feed!.Single(p => p.GetProperty("id").GetInt64() == t.Thread))!.Value;
        Assert.Equal(("done", "What finance wants"), (status.GetProperty("state").GetString(), status.GetProperty("outcome").GetString()));
    }

    [Fact]
    public async Task Reply_InAResolvedThread_OpensItAgain()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();

        await t.W.Rosa.Post(t.W.Channel, "@researcher and what about Sam's rounding point?", t.Thread);

        Assert.NotEqual("done", await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread));
    }

    [Fact]
    public async Task Reply_InAResolvedThread_MarksItsOutcomeReopened()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();

        await t.W.Rosa.Post(t.W.Channel, "@researcher and what about Sam's rounding point?", t.Thread);

        Assert.Equal("reopened", ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("state").GetString());
    }

    sealed record PersonalAgentThread(TeamAgentWorld W, FakeRunner Reviewer, long Thread) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); await W.DisposeAsync(); }
    }

    /// <summary>reviewer, Alex's personal agent in #checkout-app, resolves Alex's thread with only a summary, and its turn ends.</summary>
    static async Task<PersonalAgentThread> ReviewerResolvesAlexsThreadWithASummary()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer read the channel and resolve this")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        await McpCall.Tool(w.App, reviewer.Token, "cowork_resolve_thread", new { summary = "Read it." }, thread);
        await reviewer.End(thread);
        await Wait.Until(async () => await ThreadStatusReader.StateOf(w.Rosa, thread) == "done", "done");
        return new PersonalAgentThread(w, reviewer, thread);
    }

    [Fact]
    public async Task Resolve_WithOnlyASummary_TitlesTheOutcomeWithIt()
    {
        await using var t = await ReviewerResolvesAlexsThreadWithASummary();

        Assert.Equal("Read it.", ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Outcome_OfAPersonalAgent_HasNoSandbox()
    {
        await using var t = await ReviewerResolvesAlexsThreadWithASummary();

        Assert.Equal(JsonValueKind.Null, ThreadStatusReader.Outcome(t.W.App, t.Thread).GetProperty("sandbox").ValueKind);
    }

    [Fact]
    public async Task Reopen_ADoneThread_ClearsItsStatus()
    {
        await using var t = await ReviewerResolvesAlexsThreadWithASummary();

        (await t.W.Rosa.Http.PostAsync($"/api/threads/{t.Thread}/reopen", null)).EnsureSuccessStatusCode();

        Assert.Null(await ThreadStatusReader.StateOf(t.W.Rosa, t.Thread));
    }
}
