using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Continue in a new thread (Conversation, thread archive slice 5): nobody posts in an archived thread, so anyone who may post in its
/// channel continues it in a new one. The post goes into the same channel through the ordinary Post path, and opens a thread whose
/// ThreadStarted says which thread it continues; the new thread quotes the archived one's outcome, works on its branch, and the archived thread
/// says where it was continued. Agents get the work as usual, in a new harness session, and are pointed at the archived thread, not given it.</summary>
public class ThreadContinueTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) where Rosa asked reviewer (Alex's personal agent) to fix the rounding; it worked on the
    /// thread's branch, said what it did, resolved the thread "Rounding fixed" and Rosa archived it.</summary>
    sealed record AnArchivedThread(ProjectWorld W, long Thread) : IAsyncDisposable
    {
        public Task<HttpResponseMessage> ContinueAs(Person who, string body, string? clientId = null) =>
            who.Http.PostAsJsonAsync($"/api/threads/{Thread}/continue", new { body, clientId });
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<AnArchivedThread> RosaArchivedTheRoundingThread()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.WorkspaceReady(thread, $"cowork/please-fix-the-rounding-{thread}");
        await w.Reviewer.Say(thread, "The tax rounds per line; it now rounds the total.");
        await Resolve(w.App, w.Reviewer, thread, "Rounding fixed");
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn to end");
        (await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null)).EnsureSuccessStatusCode();
        return new AnArchivedThread(w, thread);
    }

    /// <summary>Sam continued the archived thread, asking reviewer again; returns the new thread's id.</summary>
    static async Task<long> SamContinuedItAskingReviewer(AnArchivedThread t) =>
        Id(await Json(await t.ContinueAs(t.W.Sam, "@reviewer GBP refunds are sent twice again")));

    static StoredEvent ThreadStartedOf(ProjectWorld w, long root) => w.App.Events("ThreadStarted").Single(e => e.StreamId == $"thread-{root}");

    // ---- the command ----

    [Fact]
    public async Task Continue_AnArchivedThread_PostsTheBodyInItsChannelAsTheCaller()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var post = await Json(await t.ContinueAs(t.W.Sam, "Is this the same rounding again?"));

        Assert.Equal((t.W.Channel, t.W.Sam.Id, "Is this the same rounding again?", JsonValueKind.Null),
            (post.GetProperty("channelId").GetInt64(), post.GetProperty("authorId").GetInt64(), post.GetProperty("body").GetString(), post.GetProperty("threadId").ValueKind));
    }

    [Fact]
    public async Task Continue_AnArchivedThread_OpensAThreadThatContinuesIt()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var post = Id(await Json(await t.ContinueAs(t.W.Sam, "Is this the same rounding again?")));

        var started = ThreadStartedOf(t.W, post);
        Assert.Equal((t.Thread, t.W.Sam.Id), (started.Long("continues"), started.Long("startedBy")));
    }

    [Fact]
    public async Task Continue_AThreadNotArchived_IsRefusedAndPostsNothing()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        var posts = w.App.Events("MessagePosted").Count;

        var r = await w.Sam.Http.PostAsJsonAsync($"/api/threads/{thread}/continue", new { body = "Same again?" });

        Assert.Equal((HttpStatusCode.Conflict, posts), (r.StatusCode, w.App.Events("MessagePosted").Count));
    }

    [Fact]
    public async Task Continue_BySomeoneWhoCannotSeeTheChannel_FindsNoSuchThread()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var r = await t.ContinueAs(t.W.Jo, "Same again?");          // Jo isn't in the project

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Continue_WithNothingWritten_IsRefused()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var r = await t.ContinueAs(t.W.Sam, "   ");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Continue_SentTwiceWithTheSameClientId_PostsOnce()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var first = Id(await Json(await t.ContinueAs(t.W.Sam, "Same again?", "c-1")));

        var again = Id(await Json(await t.ContinueAs(t.W.Sam, "Same again?", "c-1")));

        Assert.Equal((first, 1), (again, t.W.App.Events("ThreadStarted").Count(e => e.LongOrNull("continues") == t.Thread)));
    }

    // ---- its agents ----

    [Fact]
    public async Task Continue_MentioningAnAgent_GivesItTheWorkInTheNewThread()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var thread = await SamContinuedItAskingReviewer(t);

        var delivered = await t.W.Reviewer.NextDelivery();
        Assert.Equal(thread, delivered.ThreadId);
    }

    [Fact]
    public async Task Continue_TheAgentsFirstPrompt_PointsAtTheArchivedThreadItContinues()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        await SamContinuedItAskingReviewer(t);

        var delivered = await t.W.Reviewer.NextDelivery();
        Assert.Contains($"continues-thread=\"{t.Thread}\"", delivered.Text);
    }

    [Fact]
    public async Task Continue_TheAgentsFirstPrompt_LeavesTheArchivedThreadOut()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        await SamContinuedItAskingReviewer(t);

        var delivered = await t.W.Reviewer.NextDelivery();
        Assert.DoesNotContain("The tax rounds per line", delivered.Text);         // agents pull context: it reads the archived thread with its tools
    }

    [Fact]
    public async Task Continue_TheNewThreadsWorkspace_IsOnTheArchivedThreadsBranch()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        await SamContinuedItAskingReviewer(t);

        var delivered = await t.W.Reviewer.NextDelivery();
        Assert.Equal($"cowork/please-fix-the-rounding-{t.Thread}", delivered.ThreadWorkspace!.Branch);
    }

    [Fact]
    public async Task Continue_NotMentioningAnAgent_GivesNoAgentTheWork()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var accepted = t.W.App.Events("TaskAccepted").Count;

        await t.ContinueAs(t.W.Sam, "Noting that GBP refunds look fine now.");

        Assert.Equal(accepted, t.W.App.Events("TaskAccepted").Count);
    }

    // ---- how the threads read ----

    [Fact]
    public async Task Thread_ThatContinuesAnArchivedOne_QuotesItsOutcome()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var thread = await SamContinuedItAskingReviewer(t);

        var continues = (await Json(await t.W.Sam.Http.GetAsync($"/api/threads/{thread}"))).GetProperty("thread").GetProperty("continues");

        Assert.Equal((t.Thread, "Rounding fixed", "Rounding fixed", "Rounding fixed.", true),
            (continues.GetProperty("rootId").GetInt64(), continues.GetProperty("title").GetString(), continues.GetProperty("outcome").GetString(),
             continues.GetProperty("summary").GetString(), continues.GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task Thread_ThatContinuesAnArchivedOne_NamesItsBranch()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var thread = await SamContinuedItAskingReviewer(t);

        var continues = (await Json(await t.W.Sam.Http.GetAsync($"/api/threads/{thread}"))).GetProperty("thread").GetProperty("continues");

        Assert.Equal($"cowork/please-fix-the-rounding-{t.Thread}", continues.GetProperty("branch").GetString());
    }

    [Fact]
    public async Task Thread_ThatContinuesNothing_SaysSo()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        var summary = (await Json(await t.W.Sam.Http.GetAsync($"/api/threads/{t.Thread}"))).GetProperty("thread");

        Assert.Equal(JsonValueKind.Null, summary.GetProperty("continues").ValueKind);
    }

    [Fact]
    public async Task ArchivedThread_OnceContinued_SaysWhereItWasContinued()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var thread = await SamContinuedItAskingReviewer(t);

        var continuedIn = (await Json(await t.W.Rosa.Http.GetAsync($"/api/threads/{t.Thread}"))).GetProperty("thread").GetProperty("continuedIn").EnumerateArray().Single();

        Assert.Equal((thread, "GBP refunds are sent twice again"), (continuedIn.GetProperty("rootId").GetInt64(), continuedIn.GetProperty("title").GetString()));
    }

    [Fact]
    public async Task ArchivedThread_StaysArchivedAfterItIsContinued()
    {
        await using var t = await RosaArchivedTheRoundingThread();

        await SamContinuedItAskingReviewer(t);

        Assert.Equal("archived", (await Json(await t.W.Rosa.Http.GetAsync($"/api/threads/{t.Thread}"))).GetProperty("thread").GetProperty("status").GetProperty("state").GetString());
    }

    [Fact]
    public async Task CoworkReadChannel_ByTheNewThreadsAgent_ReadsTheArchivedThreadItContinues()
    {
        await using var t = await RosaArchivedTheRoundingThread();
        var thread = await SamContinuedItAskingReviewer(t);
        await t.W.Reviewer.NextDelivery();

        var (text, error) = await McpCall.Tool(t.W.App, t.W.Reviewer.Token, "cowork_read_channel", new { threadId = t.Thread }, thread);

        Assert.False(error);
        Assert.Contains("The tax rounds per line; it now rounds the total.", text);
    }
}
