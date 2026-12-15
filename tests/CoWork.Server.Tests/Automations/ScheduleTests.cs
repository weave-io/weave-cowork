using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Automations;

/// <summary>Schedules: a clock sends Tick when an automation's time comes, which records ScheduleDue once; a time missed while the server was
/// down runs once; a scheduled run opens its own thread, as the automation, in the schedule's channel.</summary>
public class ScheduleTests
{
    /// <summary>The clock's time of day plus <paramref name="minutes"/>, as the builder says it ("16:00", UTC).</summary>
    static string In(MovableClock clock, int minutes) => clock.GetUtcNow().AddMinutes(minutes).ToString("HH:mm");

    static async Task<(AutomationsWorld W, long Digest, MovableClock Clock)> DigestDueInTwoMinutes(object[]? steps = null)
    {
        var clock = new MovableClock();
        var w = await AutomationsWorld.CheckoutApp(clock: clock);
        var digest = await w.RosaTurnsOnTriage(w.Digest(In(clock, 2), steps));
        return (w, digest, clock);
    }

    [Fact]
    public async Task Tick_BeforeItsTime_RecordsNothing()
    {
        var (w, _, _) = await DigestDueInTwoMinutes();
        await using var __ = w;

        await w.Work();

        Assert.Empty(w.App.Events("ScheduleDue"));
    }

    [Fact]
    public async Task Tick_WhenItsTimeComes_RecordsScheduleDueInTheAutomationsStream()
    {
        var (w, digest, clock) = await DigestDueInTwoMinutes();
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(3));

        await w.Work();

        Assert.Equal($"automation-{digest}", w.App.Events("ScheduleDue").Single().StreamId);
    }

    [Fact]
    public async Task Tick_AgainAtTheSameTime_RecordsItOnce()
    {
        var (w, _, clock) = await DigestDueInTwoMinutes();
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(3));
        await w.Work();

        await w.Work();

        Assert.Single(w.App.Events("ScheduleDue"));
    }

    [Fact]
    public async Task Tick_AfterThreeDaysAway_RunsTheMissedTimeOnce()
    {
        var (w, digest, clock) = await DigestDueInTwoMinutes();
        await using var _ = w;
        clock.Pass(TimeSpan.FromDays(3));

        await w.Work();

        Assert.Equal(1, w.RunCount(digest));
    }

    [Fact]
    public async Task ScheduledRun_OpensItsThreadInTheSchedulesChannel_AsTheAutomation()
    {
        var (w, digest, clock) = await DigestDueInTwoMinutes();
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(3));

        await w.Work();

        var thread = w.App.Sql().ExecuteScalar<long>("SELECT thread_id FROM automation_runs WHERE automation_id=@digest", new { digest });
        Assert.Equal((w.CheckoutAppChannel, digest), w.App.Sql().QuerySingle<(long, long)>("SELECT channel_id, author_id FROM posts WHERE id=@thread", new { thread }));
    }

    [Fact]
    public async Task ScheduledRun_GivesFixerTheWork_ForRosa()
    {
        var (w, _, clock) = await DigestDueInTwoMinutes();
        await using var _ = w;
        clock.Pass(TimeSpan.FromMinutes(3));

        await w.Work();

        var accepted = await Wait.For(() => w.App.Events("TaskAccepted").FirstOrDefault(), "TaskAccepted");
        Assert.Equal((w.Fixer.AgentId, w.Rosa.Id), (accepted.ActorId, accepted.OnBehalfOf));
    }

    [Fact]
    public async Task Save_AScheduleWithNoDays_IsRefused()
    {
        await using var w = await AutomationsWorld.CheckoutApp();

        var r = await w.Save(w.Rosa, new
        {
            name = "Never", trigger = new { kind = "schedule", channelId = w.CheckoutAppChannel, days = Array.Empty<int>(), at = "16:00" },
            steps = new[] { new { kind = "giveWork", agentId = w.Fixer.AgentId, instruction = "Write it up." } }, whoAnswers = new { kind = "person", personId = w.Rosa.Id },
        });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, r.StatusCode);
    }
}
