using System.Net;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>The thread list: threads under their channel, most recent activity first, at most five, done ones for a day unless unread; and
/// All threads (a channel's threads) with its filters.</summary>
public class ThreadListTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members.</summary>
    static Task<ProjectWorld> CheckoutApp() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    /// <summary>Rosa asks reviewer each question in #checkout-app, in order; the threads' roots once reviewer has each.</summary>
    static async Task<long[]> RosaAsks(ProjectWorld w, params string[] questions)
    {
        var roots = new List<long>();
        foreach (var q in questions) { roots.Add(Id(await w.Rosa.Post(w.Channel, q))); await w.Reviewer.NextDelivery(); }
        return roots.ToArray();
    }

    static Task<long[]> RosaAsksSevenQuestions(ProjectWorld w) => RosaAsks(w,
        "@reviewer question 1 about refunds", "@reviewer question 2 about refunds", "@reviewer question 3 about refunds", "@reviewer question 4 about refunds",
        "@reviewer question 5 about refunds", "@reviewer question 6 about refunds", "@reviewer question 7 about refunds");

    /// <summary>reviewer answers, resolves the thread as "Refunds round per line" and ends its turn; returns once the thread is done.</summary>
    static async Task ReviewerAnswersAndResolves(ProjectWorld w, long root)
    {
        await w.Reviewer.Say(root, "Refunds round per line.");
        await Resolve(w.App, w.Reviewer, root, "Refunds round per line");
        await w.Reviewer.End(root);
        await Wait.Until(async () => State(await Thread(w.Rosa, w.Channel, root)) == "done", "the thread to be done");
    }

    static async Task Read(Person who, long root) => (await who.Http.PostAsync($"/api/threads/{root}/read", null)).EnsureSuccessStatusCode();

    /// <summary>A day (and a second) passes after the thread was resolved.</summary>
    static void ADayPassesAfterItWasResolved(TestApp app, long root)
    {
        using var c = app.Sql();
        c.Execute("UPDATE threads SET resolved_at = resolved_at - @day WHERE root_id=@root", new { day = ThreadList.DoneShownMs + 1000, root });
    }

    /// <summary>Rosa asked seven questions; reviewer answered and resolved the second a day ago, and Rosa read it (Alex didn't).</summary>
    static async Task<(ProjectWorld W, long[] Roots)> SevenThreadsTheSecondDoneADayAgo()
    {
        var w = await CheckoutApp();
        var roots = await RosaAsksSevenQuestions(w);
        await ReviewerAnswersAndResolves(w, roots[1]);
        await Read(w.Rosa, roots[1]);
        ADayPassesAfterItWasResolved(w.App, roots[1]);
        return (w, roots);
    }

    /// <summary>Rosa asked two questions and reviewer has answered in the first, which the list now shows first.</summary>
    static async Task<(ProjectWorld W, long Answered)> ReviewerAnsweringOneOfTwoThreads()
    {
        var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds", "@reviewer question 2 about refunds");
        await w.Reviewer.Say(roots[0], "Refunds round per line.");
        await Wait.Until(async () => RootId((await Listed(w.Rosa, w.Channel))[0]) == roots[0], "the answered thread to move up");
        return (w, roots[0]);
    }

    [Fact]
    public async Task ThreadList_WithSevenThreads_ShowsTheFiveWithTheMostRecentActivityNewestFirst()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsksSevenQuestions(w);

        var listed = await Listed(w.Rosa, w.Channel);

        Assert.Equal(new[] { roots[6], roots[5], roots[4], roots[3], roots[2] }, listed.Select(RootId));
    }

    [Fact]
    public async Task ThreadList_WithSevenThreads_SaysTheChannelHasSeven()
    {
        await using var w = await CheckoutApp();
        await RosaAsksSevenQuestions(w);

        var total = await Total(w.Rosa, w.Channel);

        Assert.Equal(7, total);
    }

    /// <summary>reviewer is still on Rosa's question there, so the reply waits for it.</summary>
    [Fact]
    public async Task ThreadList_AfterAReply_ShowsThatThreadFirst()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds", "@reviewer question 2 about refunds");

        await w.Sam.Post(w.Channel, "Same question here.", roots[0]);

        Assert.Equal(roots[0], RootId((await Listed(w.Rosa, w.Channel))[0]));
    }

    [Fact]
    public async Task ThreadList_AfterAnAgentAnswers_ShowsThatThreadFirst()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds", "@reviewer question 2 about refunds");

        await w.Reviewer.Say(roots[0], "Refunds round per line.");

        await Wait.Until(async () => RootId((await Listed(w.Rosa, w.Channel))[0]) == roots[0], "the answered thread to move up");
    }

    [Fact]
    public async Task ThreadList_ForAThreadAnAgentIsAnswering_SaysWhichAgentIsInIt()
    {
        var (w, _) = await ReviewerAnsweringOneOfTwoThreads();
        await using var _w = w;

        var first = (await Listed(w.Rosa, w.Channel))[0];

        Assert.Equal("reviewer", first.GetProperty("agents")[0].GetProperty("handle").GetString());
    }

    [Fact]
    public async Task ThreadList_ForAThreadAnAgentIsAnswering_SaysWhoStartedIt()
    {
        var (w, _) = await ReviewerAnsweringOneOfTwoThreads();
        await using var _w = w;

        var first = (await Listed(w.Rosa, w.Channel))[0];

        Assert.Equal(w.Rosa.Id, first.GetProperty("startedBy").GetInt64());
    }

    [Fact]
    public async Task ThreadList_ForAThreadAnAgentIsAnswering_SaysItIsWorking()
    {
        var (w, _) = await ReviewerAnsweringOneOfTwoThreads();
        await using var _w = w;

        var first = (await Listed(w.Rosa, w.Channel))[0];

        Assert.Equal("working", State(first));
    }

    [Fact]
    public async Task ThreadList_ForAResolvedThread_SaysItIsDone()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds");
        await w.Reviewer.Say(roots[0], "Refunds round per line.");

        await Resolve(w.App, w.Reviewer, roots[0], "Refunds round per line");
        await w.Reviewer.End(roots[0]);

        await Wait.Until(async () => State((await Listed(w.Rosa, w.Channel))[0]) == "done", "the thread to be done");
    }

    [Fact]
    public async Task ThreadList_ForAResolvedThread_ShowsItsOutcomesTitle()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds");
        await ReviewerAnswersAndResolves(w, roots[0]);

        var listed = await Listed(w.Rosa, w.Channel);

        Assert.Equal("Refunds round per line", Title(listed[0]));
    }

    [Fact]
    public async Task ThreadList_ForAResolvedThreadSheHasRead_StillShowsItWithNothingUnread()
    {
        await using var w = await CheckoutApp();
        var roots = await RosaAsks(w, "@reviewer question 1 about refunds", "@reviewer question 2 about refunds");
        await ReviewerAnswersAndResolves(w, roots[1]);

        await Read(w.Rosa, roots[1]);

        Assert.Equal((roots[1], 0), (await Listed(w.Rosa, w.Channel)).Select(t => (RootId(t), Unread(t))).First());
    }

    [Fact]
    public async Task ThreadList_ADayAfterAThreadSheReadWasResolved_LeavesItOut()
    {
        var (w, roots) = await SevenThreadsTheSecondDoneADayAgo();
        await using var _w = w;

        var listed = await Listed(w.Rosa, w.Channel);

        Assert.DoesNotContain(roots[1], listed.Select(RootId));
    }

    /// <summary>Alex hasn't read reviewer's answer, so the done thread stays in his list.</summary>
    [Fact]
    public async Task ThreadList_ADayAfterAThreadWasResolved_KeepsItForSomeoneWithAnUnreadReply()
    {
        var (w, roots) = await SevenThreadsTheSecondDoneADayAgo();
        await using var _w = w;

        var listed = await Listed(w.Alex, w.Channel);

        Assert.Equal(1, Unread(listed.First(t => RootId(t) == roots[1])));
    }

    [Fact]
    public async Task Threads_FilteredByDone_ListOnlyDoneThreadsHoweverOld()
    {
        var (w, roots) = await SevenThreadsTheSecondDoneADayAgo();
        await using var _w = w;

        var done = await Threads(w.Rosa, w.Channel, "done");

        Assert.Equal(new[] { roots[1] }, done);
    }

    [Fact]
    public async Task Threads_FilteredByOpen_LeaveOutDoneThreads()
    {
        var (w, _) = await SevenThreadsTheSecondDoneADayAgo();
        await using var _w = w;

        var open = await Threads(w.Rosa, w.Channel, "open");

        Assert.Equal(6, open.Length);
    }

    [Fact]
    public async Task Threads_Unfiltered_ListEveryThread()
    {
        var (w, _) = await SevenThreadsTheSecondDoneADayAgo();
        await using var _w = w;

        var all = await Threads(w.Rosa, w.Channel);

        Assert.Equal(7, all.Length);
    }

    [Fact]
    public async Task Threads_WithAFilterThereIsNot_AreRefused()
    {
        await using var w = await CheckoutApp();

        var r = await w.Rosa.Http.GetAsync($"/api/channels/{w.Channel}/threads?filter=mine");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
