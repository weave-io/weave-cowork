using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Agents;

/// <summary>Take reply (tasks-from-mentions): a post reaches an agent only when its task takes it, and is wrapped with who's speaking when the
/// prompt is sent, so the agent sees the post as it is then, and TurnStarted records exactly what it was sent.</summary>
public class TakeReplyTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from Alex only, and Alex's thread where reviewer answered.</summary>
    static async Task<(ProjectWorld W, long Thread)> AlexsThreadWithReviewer()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");
        var thread = (await w.Alex.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);
        return (w, thread);
    }

    [Fact]
    public async Task Reply_ThatMentionsTheAgent_BySomeoneItDoesNotTakeWorkFrom_IsRefusedForItsGrant()
    {
        var (w, thread) = await AlexsThreadWithReviewer();
        await using var _ = w;

        await w.Rosa.Post(w.Channel, "@reviewer and the tests too", thread);

        Assert.Equal("owner", w.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.reason') FROM events WHERE type='WorkRefused'"));
    }

    [Fact]
    public async Task Reply_ByTheOwner_IsSentWrappedWithItsAuthor()
    {
        var (w, thread) = await AlexsThreadWithReviewer();
        await using var _ = w;

        await w.Alex.Post(w.Channel, "@reviewer and the tests too", thread);

        Assert.Contains(">@reviewer and the tests too</cowork-message>", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_RedactedAfterItsTurnStarted_IsRedactedInTheTurnsPrompt()
    {
        var (w, thread) = await AlexsThreadWithReviewer();
        await using var _ = w;
        var reply = (await w.Alex.Post(w.Channel, "@reviewer the card number is 4242", thread)).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        (await w.Alex.Http.PostAsync($"/api/posts/{reply}/redact", null)).EnsureSuccessStatusCode();

        Assert.Equal("[redacted]", w.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.prompt') FROM events WHERE type='TurnStarted' AND json_extract(data,'$.postId')=@reply", new { reply }));
    }
}

/// <summary>Give work from somewhere other than a mention (what automations send): the agent is given the work a post asks for, for a person,
/// with a cause, and nobody mentioned it.</summary>
public class GiveWorkWithoutAMentionTests
{
    static Dispatcher DispatcherOf(TestApp app) => app.Services.GetRequiredService<Dispatcher>();

    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members, and Rosa's post that mentions nobody.</summary>
    static async Task<(ProjectWorld W, long Post)> RosasPostWithoutAMention()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var post = (await w.Rosa.Post(w.Channel, "the totals are off by a cent")).GetProperty("id").GetInt64();
        return (w, post);
    }

    [Fact]
    public async Task GiveWork_ForAPostWithoutAMention_SendsTheAgentThePost()
    {
        var (w, post) = await RosasPostWithoutAMention();
        await using var _ = w;

        await DispatcherOf(w.App).GiveWork(post, w.Reviewer.AgentId, w.Rosa.Id, new WorkCause(Run: "run-7"));

        var prompt = await w.Reviewer.NextDelivery();
        Assert.Equal((post, true), (prompt.ThreadId, prompt.Text.Contains("from=\"@rosa\"")));
    }

    [Fact]
    public async Task GiveWork_ForAPostWithoutAMention_RecordsItsRunOnTheTask()
    {
        var (w, post) = await RosasPostWithoutAMention();
        await using var _ = w;

        await DispatcherOf(w.App).GiveWork(post, w.Reviewer.AgentId, w.Rosa.Id, new WorkCause(Run: "run-7"));

        Assert.Equal("run-7", w.App.Events("TaskAccepted").Single().Data.GetProperty("run").GetString());
    }

    [Fact]
    public async Task GiveWork_ForSomeoneTheAgentDoesNotTakeWorkFrom_SaysWhy()
    {
        var (w, post) = await RosasPostWithoutAMention();
        await using var _ = w;

        var given = await DispatcherOf(w.App).GiveWork(post, w.Reviewer.AgentId, w.Jo.Id, new WorkCause(Run: "run-7"));

        Assert.Equal(WorkRefusal.Members, given.Refused);
    }

    [Fact]
    public async Task GiveWork_ForAPostThatDoesNotExist_IsRefusedWithNothingRecorded()
    {
        var (w, _) = await RosasPostWithoutAMention();
        await using var __ = w;

        var given = await DispatcherOf(w.App).GiveWork(9999, w.Reviewer.AgentId, w.Rosa.Id, new WorkCause(Run: "run-7"));

        Assert.Equal((WorkRefusal.NoPost, 0), (given.Refused, w.App.Events("TaskAccepted", "WorkRefused").Count));
    }

    [Fact]
    public async Task GiveWork_ForAServicesPost_SendsThePostSaidByTheService()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        await reviewer.Connect();
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Deploys}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        (await w.Post(w.MainBranchToken(), "deploys", "Deploy of checkout-app 7b41e0d failed")).EnsureSuccessStatusCode();
        var post = w.App.Events("MessagePosted").Single().Data.GetProperty("postId").GetInt64();

        await DispatcherOf(w.App).GiveWork(post, reviewer.AgentId, w.Alex.Id, new WorkCause(Run: "run-8"));

        Assert.Contains(">Deploy of checkout-app 7b41e0d failed</cowork-message>", (await reviewer.NextDelivery()).Text);
    }
}
