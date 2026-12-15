using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>Give work (tasks-from-mentions): a mention of an agent in the channel gives it the work, and Agents decides. An accepted task is
/// recorded in its own stream, task-{thread}-{agent}, and opens the thread with the agent in it; a refused one is recorded there with why, and
/// no thread opens.</summary>
public class GiveWorkTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members.</summary>
    static Task<ProjectWorld> ReviewerTakingWorkFromMembers() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    /// <summary>Checkout app with reviewer taking work from Alex (its owner) only.</summary>
    static Task<ProjectWorld> ReviewerTakingWorkFromAlexOnly() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");

    static async Task<long> RosaAsksReviewer(ProjectWorld w, long? thread = null) =>
        (await w.Rosa.Post(w.Channel, "@reviewer please check the totals", thread)).GetProperty("id").GetInt64();

    static string[] TypesIn(ProjectWorld w, string stream) =>
        w.App.Sql().Query<string>("SELECT type FROM events WHERE stream_id=@stream ORDER BY position", new { stream }).ToArray();

    [Fact]
    public async Task Mention_OfAnAgentThatTakesTheWork_RecordsTaskAcceptedInTheTasksStream()
    {
        await using var w = await ReviewerTakingWorkFromMembers();

        var post = await RosaAsksReviewer(w);

        Assert.Equal("TaskAccepted", TypesIn(w, $"task-{post}-{w.Reviewer.AgentId}")[0]);
    }

    [Fact]
    public async Task TaskAccepted_IsTheAgentsOnBehalfOfWhoMentionedIt()
    {
        await using var w = await ReviewerTakingWorkFromMembers();

        await RosaAsksReviewer(w);

        var accepted = w.App.Events("TaskAccepted").Single();
        Assert.Equal((w.Reviewer.AgentId, w.Rosa.Id), (accepted.ActorId, accepted.OnBehalfOf));
    }

    [Fact]
    public async Task AcceptedTask_OpensTheThreadAndAddsTheAgent()
    {
        await using var w = await ReviewerTakingWorkFromMembers();

        var post = await RosaAsksReviewer(w);

        Assert.Equal(new[] { "ThreadStarted", "AgentJoinedThread" }, TypesIn(w, $"thread-{post}").Take(2));
    }

    [Fact]
    public async Task ThreadStarted_IsCausedByTheTaskThatOpenedIt()
    {
        await using var w = await ReviewerTakingWorkFromMembers();

        await RosaAsksReviewer(w);

        Assert.Equal(w.App.Events("TaskAccepted").Single().Position, w.App.Events("ThreadStarted").Single().Causation);
    }

    [Fact]
    public async Task Mention_AgainInTheThreadWhileTheTaskIsOpen_DoesNotAcceptItAgain()
    {
        await using var w = await ReviewerTakingWorkFromMembers();
        var thread = await RosaAsksReviewer(w);

        await RosaAsksReviewer(w, thread);

        Assert.Single(w.App.Events("TaskAccepted"));
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_RecordsWorkRefusedWithWhyInTheTasksStream()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var post = await RosaAsksReviewer(w);

        Assert.Equal("owner", w.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.reason') FROM events WHERE stream_id=@s AND type='WorkRefused'",
            new { s = $"task-{post}-{w.Reviewer.AgentId}" }));
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_OpensNoThread()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksReviewer(w);

        Assert.Empty(w.App.Events("ThreadStarted"));
    }

    [Fact]
    public async Task Mention_ByTheOwnerAfterARefusal_AcceptsTheTask()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        var thread = await RosaAsksReviewer(w);

        await w.Alex.Post(w.Channel, "@reviewer please check the totals", thread);

        Assert.Equal(new[] { "WorkRefused", "TaskAccepted" }, TypesIn(w, $"task-{thread}-{w.Reviewer.AgentId}").Take(2));
    }
}
