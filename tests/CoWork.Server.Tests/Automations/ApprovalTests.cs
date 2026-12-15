using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>Approval steps and the Post step: after its agent answers, a run asks who answers for it; only they may answer. Yes goes on (the
/// agent's answer posts as the agent, via the automation); no, or no answer in 24 hours, ends the run there and says so.</summary>
public class ApprovalTests
{
    /// <summary>Friday digest came due; fixer was given the week, said it would read the channel, used a tool and answered "Shipped: saved cards
    /// and the refund fix."; the run asks Rosa.</summary>
    static async Task<(AutomationsWorld W, long Digest, MovableClock Clock, long Card)> DigestWaitingForRosa()
    {
        var clock = new MovableClock();
        var w = await AutomationsWorld.CheckoutApp(clock: clock);
        var digest = await w.RosaTurnsOnTriage(w.Digest(clock.GetUtcNow().AddMinutes(2).ToString("HH:mm")));
        clock.Pass(TimeSpan.FromMinutes(3));
        await w.Work();
        var prompt = await w.Fixer.NextDelivery();
        await w.Fixer.Say(prompt.ThreadId, "I'll read the channel first.");
        await w.Fixer.UsedATool(prompt.ThreadId);
        await w.Fixer.Say(prompt.ThreadId, "Shipped: saved cards and the refund fix.");
        await w.Fixer.End(prompt.ThreadId);
        var asked = await Wait.For(() => w.App.Events("ApprovalAsked").FirstOrDefault(), "the approval to be asked");
        return (w, digest, clock, asked.Long("postId"));
    }

    static Task<HttpResponseMessage> Answer(Person p, long card, string answer) => p.Http.PostAsJsonAsync($"/api/approvals/{card}/answer", new { answer });

    [Fact]
    public async Task AfterTheAgentAnswers_TheRunAsksWhoAnswersForIt()
    {
        var (w, _, _, card) = await DigestWaitingForRosa();
        await using var __ = w;

        var meta = JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE id=@card AND kind='approval'", new { card })!).RootElement.GetProperty("approval");

        Assert.Equal((w.Rosa.Id, "pending"), (meta.GetProperty("forId").GetInt64(), meta.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Answer_BySomeoneElse_IsRefused()
    {
        var (w, _, _, card) = await DigestWaitingForRosa();
        await using var __ = w;

        var r = await Answer(w.Sam, card, "yes");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Yes_PostsTheLastMessageOfTheAgentsAnswerInGeneral_AsTheAgentViaTheAutomation()
    {
        var (w, digest, _, card) = await DigestWaitingForRosa();
        await using var __ = w;

        (await Answer(w.Rosa, card, "yes")).EnsureSuccessStatusCode();

        await w.RunsOf(digest);
        var posted = w.App.Sql().QuerySingle<(long AuthorId, string Body, string Via)>("SELECT author_id, body, json_extract(meta,'$.via.name') FROM posts WHERE channel_id=@g AND thread_id IS NULL ORDER BY id DESC LIMIT 1", new { g = w.General });
        Assert.Equal((w.Fixer.AgentId, "Shipped: saved cards and the refund fix.", "Friday digest"), posted);
    }

    [Fact]
    public async Task No_EndsTheRunWithoutPosting_AndSaysSo()
    {
        var (w, digest, _, card) = await DigestWaitingForRosa();
        await using var __ = w;

        (await Answer(w.Rosa, card, "no")).EnsureSuccessStatusCode();

        var finished = (await w.RunsOf(digest)).Single(e => e.Type == "RunFinished");
        Assert.Equal(("declined at the approval", 0), (finished.Str("reason"), w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE channel_id=@g AND author_id=@f", new { g = w.General, f = w.Fixer.AgentId })));
    }

    [Fact]
    public async Task NoAnswerIn24Hours_ExpiresTheApproval_AndEndsTheRun()
    {
        var (w, digest, clock, _) = await DigestWaitingForRosa();
        await using var __ = w;
        clock.Pass(TimeSpan.FromHours(25));

        await w.Work();

        Assert.Equal(["ApprovalExpired"], (await w.RunsOf(digest)).Where(e => e.Type.StartsWith("Approval") && e.Type != "ApprovalAsked").Select(e => e.Type));
    }

    [Fact]
    public async Task TheApproval_IsInRosasActivity_AndCountedWithHerAsks()
    {
        var (w, _, _, card) = await DigestWaitingForRosa();
        await using var __ = w;

        var activity = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/activity");
        var unread = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/unread");

        Assert.Equal((card, 1L), (activity.GetProperty("approvals")[0].GetProperty("postId").GetInt64(), unread.GetProperty("asks").GetInt64()));
    }

    [Fact]
    public async Task APostStepWithText_PostsAsTheAutomation()
    {
        var clock = new MovableClock();
        await using var w = await AutomationsWorld.CheckoutApp(clock: clock);
        var standup = await w.RosaTurnsOnTriage(w.Digest(clock.GetUtcNow().AddMinutes(2).ToString("HH:mm"),
            [new { kind = "post", channelId = w.CheckoutAppChannel, text = "Standup in 5 minutes in #checkout-standup." }], name: "Standup reminder"));
        clock.Pass(TimeSpan.FromMinutes(3));

        await w.Work();

        await w.RunsOf(standup);
        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE author_id=@standup AND body='Standup in 5 minutes in #checkout-standup.'", new { standup }));
    }
}
