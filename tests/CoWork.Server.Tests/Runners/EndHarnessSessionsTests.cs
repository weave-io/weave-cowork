using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Runners;

/// <summary>End harness sessions (Runners, thread archive slice 6): an archived thread with a personal agent in it sends that agent's runner
/// EndThread, now or when it next connects, once per connection until the runner answers HarnessSessionEnded, which is recorded in the thread's
/// stream; after that it's never sent again. A team agent's thread is left to its sandbox (Retire an archived thread's sandbox).</summary>
public class EndHarnessSessionsTests
{
    /// <summary>Rosa asked reviewer (Alex's personal agent) <paramref name="text"/> in #checkout-app; it made its worktree and its turn ended.</summary>
    static async Task<long> ReviewerWorkedOn(ProjectWorld w, string text)
    {
        var thread = Id(await w.Rosa.Post(w.Channel, text));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.WorkspaceReady(thread, "cowork/rounding");
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@thread", new { thread }) == 0, "the turn to end");
        return thread;
    }

    static async Task Archive(ProjectWorld w, long thread) => (await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null)).EnsureSuccessStatusCode();

    /// <summary>Rosa archived her thread with reviewer about the rounding.</summary>
    static async Task<long> RosaArchivedHerThreadWithReviewer(ProjectWorld w)
    {
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");
        await Archive(w, thread);
        return thread;
    }

    static Task<ProjectWorld> CheckoutApp() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    static List<StoredEvent> Ended(ProjectWorld w, long thread) => w.App.Events("HarnessSessionEnded").Where(e => e.StreamId == $"thread-{thread}").ToList();

    static async Task RunnerGoesOffline(ProjectWorld w)
    {
        await w.Reviewer.Disconnect();
        await Wait.Until(() => !w.App.Services.GetRequiredService<RunnerRegistry>().IsOnline(w.Reviewer.AgentId), "the runner to be offline");
    }

    // ---- sending EndThread ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Archive_OfAThreadWithAPersonalAgent_SendsItsRunnerEndThread()
    {
        await using var w = await CheckoutApp();

        var thread = await RosaArchivedHerThreadWithReviewer(w);

        Assert.Equal(thread, (await w.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task EndThread_SaysWhereTheThreadWorked_SoARestartedRunnerFindsItsWorktree()
    {
        await using var w = await CheckoutApp();
        await RosaArchivedHerThreadWithReviewer(w);

        var end = await w.Reviewer.NextEnd();

        Assert.Equal((w.Project, "repository", "/srv/git/checkout-app.git", "main"), (end.ProjectId, end.ThreadWorkspace?.Kind, end.ThreadWorkspace?.Url, end.BaseBranch));
        Assert.StartsWith("cowork/please-fix-the-rounding", end.ThreadWorkspace?.Branch);
    }

    [Fact]
    public async Task Archive_WhileTheRunnerIsOffline_SendsEndThreadWhenItNextConnects()
    {
        await using var w = await CheckoutApp();
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");
        await RunnerGoesOffline(w);
        await Archive(w, thread);

        await w.Reviewer.Connect();

        Assert.Equal(thread, (await w.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task EndThread_IsSentOnceOnAConnection_EvenBeforeTheRunnerAnswers()
    {
        await using var w = await CheckoutApp();
        await RosaArchivedHerThreadWithReviewer(w);
        await w.Reviewer.NextEnd();
        var second = await ReviewerWorkedOn(w, "@reviewer and the cart total");

        await Archive(w, second);

        Assert.Equal(second, (await w.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task Connect_OfARunnerThatNeverAnswered_SendsEndThreadAgain()
    {
        await using var w = await CheckoutApp();
        var thread = await RosaArchivedHerThreadWithReviewer(w);
        await w.Reviewer.NextEnd();
        await RunnerGoesOffline(w);

        await w.Reviewer.Connect();

        Assert.Equal(thread, (await w.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task Connect_AfterTheRunnerAnswered_DoesNotSendEndThreadAgain()
    {
        await using var w = await CheckoutApp();
        var first = await RosaArchivedHerThreadWithReviewer(w);
        await w.Reviewer.NextEnd();
        await w.Reviewer.EndedThread(first);
        await RunnerGoesOffline(w);
        await w.Reviewer.Connect();
        var second = await ReviewerWorkedOn(w, "@reviewer and the cart total");

        await Archive(w, second);

        Assert.Equal(second, (await w.Reviewer.NextEnd()).ThreadId);
    }

    [Fact]
    public async Task ToEnd_LeavesOutATeamAgentsThread_WhoseSandboxIsRetiredInstead()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, create) = await w.Ask(w.Rosa, "@researcher look at the cart");
        await using (var box = await w.Start(create.Spec)) { await box.NextDelivery(); await box.End(); }
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@thread", new { thread }) == 0, "the turn to end");
        (await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null)).EnsureSuccessStatusCode();

        var toEnd = w.App.Services.GetRequiredService<EndHarnessSessions>().ToEnd();

        Assert.Empty(toEnd);
    }

    /// <summary>Sam continues the archived thread in a new one, as Continue in a new thread records it: ThreadStarted on a new post, with the
    /// archived thread's slug (so it works on the same branch) and which thread it continues.</summary>
    static async Task<long> SamContinues(ProjectWorld w, long archived)
    {
        var post = Id(await w.Sam.Post(w.Channel, "Picking the rounding up again"));
        var slug = w.App.Sql().ExecuteScalar<string>("SELECT slug FROM threads WHERE root_id=@archived", new { archived });
        w.App.Services.GetRequiredService<IEventStore>().Append(new[] { new NewEvent($"thread-{post}", "ThreadStarted",
            new { rootId = post, channelId = w.Channel, startedBy = w.Sam.Id, slug, continues = archived }, null, w.Sam.Id) });
        return post;
    }

    [Fact]
    public async Task EndThread_ForAThreadNobodyContinues_HasTheRunnerRemoveItsWorkspace()
    {
        await using var w = await CheckoutApp();
        await RosaArchivedHerThreadWithReviewer(w);

        var end = await w.Reviewer.NextEnd();

        Assert.False(end.KeepWorkspace);
    }

    [Fact]
    public async Task EndThread_ReachingARunnerAfterSomeoneContinuedTheThread_KeepsTheWorkspaceTheNewThreadWorksIn()
    {
        await using var w = await CheckoutApp();
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");
        await RunnerGoesOffline(w);
        await Archive(w, thread);
        await SamContinues(w, thread);

        await w.Reviewer.Connect();

        var end = await w.Reviewer.NextEnd();
        Assert.Equal((thread, true), (end.ThreadId, end.KeepWorkspace));
    }

    [Fact]
    public async Task EndThread_ReachingARunnerFromBeforeKeepWorkspace_AfterSomeoneContinuedTheThread_GivesItNoWorkspaceToRemove()
    {
        // a runner from between EndThread (#246) and KeepWorkspace (#253) ignores KeepWorkspace and removes the ThreadWorkspace it's given
        await using var w = await CheckoutApp();
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");
        await RunnerGoesOffline(w);
        await Archive(w, thread);
        await SamContinues(w, thread);
        w.Reviewer.KnowsKeepWorkspace = false;

        await w.Reviewer.Connect();

        var end = await w.Reviewer.NextEndBeforeKeepWorkspace();
        Assert.Equal((thread, (ThreadWorkspace?)null), (end.ThreadId, end.ThreadWorkspace));
    }

    // ---- the runner's answer ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task HarnessSessionEnded_FromTheRunner_IsRecordedInTheThreadsStreamAsTheAgent()
    {
        await using var w = await CheckoutApp();
        var thread = await RosaArchivedHerThreadWithReviewer(w);
        await w.Reviewer.NextEnd();

        await w.Reviewer.EndedThread(thread, ThreadEnd.Removed, "cowork/rounding", branchKept: true, reason: "cowork/rounding has 1 commit not on main, so the branch is kept");

        var ended = Ended(w, thread).Single();
        Assert.Equal((w.Reviewer.AgentId, w.Reviewer.AgentId, "removed", "cowork/rounding", true), (ended.ActorId, ended.Long("agentId"), ended.Str("worktree"), ended.Str("branch"), ended.Bool("branchKept")));
    }

    [Fact]
    public async Task HarnessSessionEnded_SaidTwice_IsRecordedOnce()
    {
        await using var w = await CheckoutApp();
        var thread = await RosaArchivedHerThreadWithReviewer(w);
        await w.Reviewer.NextEnd();

        await w.Reviewer.EndedThread(thread);
        await w.Reviewer.EndedThread(thread);

        Assert.Single(Ended(w, thread));
    }

    [Fact]
    public async Task HarnessSessionEnded_ForAThreadThatIsNotArchived_IsRefused()
    {
        await using var w = await CheckoutApp();
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");

        await Assert.ThrowsAsync<HubException>(() => w.Reviewer.EndedThread(thread));

        Assert.Empty(Ended(w, thread));
    }

    [Fact]
    public async Task Archive_ForARunnerFromBeforeEndThread_LeavesItWorking()
    {
        await using var w = await CheckoutApp();
        var thread = await ReviewerWorkedOn(w, "@reviewer please fix the rounding");
        await RunnerGoesOffline(w);
        w.Reviewer.HearsEndThread = false;
        await w.Reviewer.Connect();
        await Archive(w, thread);

        await w.Rosa.Post(w.Channel, "@reviewer one more thing");

        Assert.Contains("one more thing", (await w.Reviewer.NextDelivery()).Text);
    }
}
