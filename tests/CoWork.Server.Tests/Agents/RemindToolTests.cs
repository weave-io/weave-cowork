using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// cowork_remind (everyday conversation, slice 9): an agent sets a reminder for whoever gave it the work in this thread, and nobody else; it is
/// that person's, in their Later, set by the agent.
/// </summary>
public class RemindToolTests
{
    static string InADay() => DateTimeOffset.UtcNow.AddDays(1).ToString("o");

    [Fact]
    public async Task Remind_WhoeverGaveTheWork_PutsItInTheirLaterSetByTheAgent()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        var (_, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = InADay(), what = "Merge the refunds fix once CI on main is green" });

        var reminder = (await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/later")).GetProperty("reminders").EnumerateArray().Single();
        Assert.Equal((false, t.W.ResearcherId, "Merge the refunds fix once CI on main is green"), (error, reminder.GetProperty("setBy").GetInt64(), reminder.GetProperty("note").GetString()));
    }

    [Fact]
    public async Task Remind_IsRecordedInThePersonsStreamByTheAgent()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = InADay(), what = "Merge the refunds fix" });

        var set = t.W.App.Events("ReminderSet").Single();
        Assert.Equal(($"person-{t.W.Rosa.Id}", (long?)t.W.ResearcherId), (set.StreamId, set.ActorId));
    }

    [Fact]
    public async Task Remind_SomeoneWhoDidntGiveTheWork_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        var refused = await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = InADay(), what = "Review the fix", person = "@sam" });

        Assert.Equal(("researcher can only remind whoever gave it this work, Rosa (handle rosa), not sam.", true), refused);
    }

    /// <summary>An answer that copied "Rosa (@rosa)" would mention her: the refusal names people without @.</summary>
    [Fact]
    public async Task Remind_SomeoneWhoDidntGiveTheWork_NamesBothWithoutAnAt()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        var (refused, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = InADay(), what = "Review the fix", person = "@sam" });

        Assert.DoesNotContain("@", refused);
    }

    [Fact]
    public async Task Remind_AtATimeThatPassed_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        var (_, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = DateTimeOffset.UtcNow.AddHours(-1).ToString("o"), what = "Merge it" });

        Assert.True(error);
    }

    [Fact]
    public async Task Remind_SomeoneElse_SeesNothingInTheirLater()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher merge the refunds fix once CI is green");

        await McpCall.Tool(t.W.App, t.Token, "cowork_remind", new { when = InADay(), what = "Merge the refunds fix" });

        Assert.Empty((await t.W.Sam.Http.GetFromJsonAsync<JsonElement>("/api/later")).GetProperty("reminders").EnumerateArray());
    }
}
