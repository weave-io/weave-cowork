using Microsoft.Extensions.DependencyInjection;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Runs, grouping and limits: a post with the same key as an open run, within its window, joins that run's thread (RunGrouped); an
/// automation starts at most so many runs an hour (RunSkipped); and a post one of its own runs made is skipped, saying so.</summary>
public class RunGroupingTests
{
    const string Failed = "Deploy of checkout-app 7b41e0d to production failed at migrate (exit 1)";
    const string FailedAgain = "Deploy of checkout-app 7b41e0d to production failed at migrate (exit 1), retry 2";

    static async Task<(AutomationsWorld W, long Triage)> TriageGroupedByCommit(MovableClock? clock = null, int? runsAnHour = null)
    {
        var w = await AutomationsWorld.CheckoutApp(clock: clock);
        return (w, await w.RosaTurnsOnTriage(w.TriageFailedDeploys(groupBy: "commit", runsAnHour: runsAnHour)));
    }

    [Fact]
    public async Task ARetryOfTheSameCommit_WithinTheWindow_JoinsTheOpenRun()
    {
        var (w, triage) = await TriageGroupedByCommit();
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);

        await w.CiPosts(FailedAgain);

        var grouped = (await w.RunsOf(triage, 2)).Single(e => e.Type == "RunGrouped");
        Assert.Equal((2L, 1L, "7b41e0d"), (grouped.Long("n"), grouped.Long("joined"), grouped.Str("key")));
    }

    [Fact]
    public async Task ARetryOfTheSameCommit_StartsNoSecondTask()
    {
        var (w, triage) = await TriageGroupedByCommit();
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);

        await w.CiPosts(FailedAgain);

        await w.RunsOf(triage, 2);
        Assert.Single(w.App.Events("TaskAccepted"));
    }

    [Fact]
    public async Task ARetryOfTheSameCommit_IsToldToTheAgentInTheOpenRunsThread()
    {
        var (w, triage) = await TriageGroupedByCommit();
        await using var _ = w;
        var first = await w.CiPosts(Failed);
        await w.RunsOf(triage);

        var retry = await w.CiPosts(FailedAgain);

        await w.RunsOf(triage, 2);
        var line = await Wait.For(() => w.App.Events("TaskTookReply").Skip(1).FirstOrDefault(), "fixer to take the line");
        Assert.Equal((first, $"{w.CheckoutAppCi}"), (line.Long("threadId"), w.App.Sql().ExecuteScalar<string>("SELECT json_extract(meta,'$.automation.grouped.authorId') FROM posts WHERE id=@id", new { id = line.Long("postId") })));
    }

    [Fact]
    public async Task AnotherCommit_StartsARunOfItsOwn()
    {
        var (w, triage) = await TriageGroupedByCommit();
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);

        await w.CiPosts("Deploy of checkout-app 2e8d4b7 to production failed at smoke-test");

        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "finished" }, await w.RunStates(triage, 2));
    }

    [Fact]
    public async Task TheSameCommit_AfterTheWindow_StartsARunOfItsOwn()
    {
        var clock = new MovableClock();
        var (w, triage) = await TriageGroupedByCommit(clock);
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);
        clock.Pass(TimeSpan.FromMinutes(31));

        await w.CiPosts(FailedAgain);

        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "finished" }, await w.RunStates(triage, 2));
    }

    [Fact]
    public async Task ABurstOf23Posts_Starts10Runs_AndSkipsTheRestForTheHourlyLimit()
    {
        var (w, triage) = await TriageGroupedByCommit();
        await using var _ = w;

        for (var i = 0; i < 23; i++) await w.CiPosts($"Deploy of checkout-app {i:x2}e8d4b7 failed at build");

        var states = (await w.RunStates(triage, 23)).Values.GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(new Dictionary<string, int> { ["finished"] = 10, ["skipped"] = 13 }, states);
    }

    [Fact]
    public async Task ARunSkippedForTheHourlyLimit_SaysSo()
    {
        var (w, triage) = await TriageGroupedByCommit(runsAnHour: 1);
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);

        await w.CiPosts("Deploy of checkout-app 2e8d4b7 to production failed at smoke-test");

        await w.RunStates(triage, 2);
        Assert.Equal("the hourly limit", w.App.Events("RunSkipped").Single().Str("reason"));
    }

    [Fact]
    public async Task TheHourlyLimit_AnHourLater_LetsRunsStartAgain()
    {
        var clock = new MovableClock();
        var (w, triage) = await TriageGroupedByCommit(clock, runsAnHour: 1);
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);
        clock.Pass(TimeSpan.FromMinutes(61));

        await w.CiPosts("Deploy of checkout-app 2e8d4b7 to production failed at smoke-test");

        Assert.Equal(new Dictionary<long, string> { [1] = "finished", [2] = "finished" }, await w.RunStates(triage, 2));
    }

    [Fact]
    public async Task ARunOlderThan90Days_LeavesTheRuns()
    {
        var clock = new MovableClock();
        var (w, triage) = await TriageGroupedByCommit(clock);
        await using var _ = w;
        await w.CiPosts(Failed);
        await w.RunsOf(triage);
        clock.Pass(TimeSpan.FromDays(91));

        w.App.Services.GetRequiredService<AutomationRuns>().Forget(clock.GetUtcNow().ToUnixTimeMilliseconds());

        Assert.Equal(0, w.RunCount(triage));
    }
}
