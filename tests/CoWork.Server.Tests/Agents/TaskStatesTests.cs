using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Agents;

/// <summary>Task states (tasks-from-mentions): where reviewer's task in Rosa's thread stands, read from its events and what reviewer does there.</summary>
public class TaskStatesTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) where Rosa asked reviewer, which takes work from the project's members, for a fix.</summary>
    sealed record RosasTask(ProjectWorld W, long Thread) : IAsyncDisposable
    {
        public string State => W.App.Sql().ExecuteScalar<string>("SELECT state FROM tasks WHERE thread_id=@Thread AND agent_id=@a", new { Thread, a = W.Reviewer.AgentId })!;
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<RosasTask> RosaGaveReviewerWork()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();
        return new RosasTask(w, thread);
    }

    static async Task<RosasTask> ReviewerIsWorkingOnIt()
    {
        var t = await RosaGaveReviewerWork();
        await t.W.Reviewer.NextDelivery();
        return t;
    }

    [Fact]
    public async Task Task_BeforeItsFirstTurn_IsAccepted()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        await w.Reviewer.DisposeAsync();          // its runner is offline: the prompt waits
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();

        Assert.Equal("accepted", w.App.Sql().ExecuteScalar<string>("SELECT state FROM tasks WHERE thread_id=@thread", new { thread }));
    }

    [Fact]
    public async Task Task_WhileItsTurnRuns_IsWorking()
    {
        await using var t = await ReviewerIsWorkingOnIt();

        Assert.Equal("working", t.State);
    }

    [Fact]
    public async Task Task_WhileItsAskWaitsForAnAnswer_IsWaiting()
    {
        await using var t = await ReviewerIsWorkingOnIt();

        await t.W.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(t.Thread, "req1", "run the tests", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));

        Assert.Equal("waiting", t.State);
    }

    [Fact]
    public async Task Task_WhenItsTurnEnds_IsAcceptedAgain()
    {
        await using var t = await ReviewerIsWorkingOnIt();

        await t.W.Reviewer.End(t.Thread);

        await Wait.Until(() => t.State == "accepted", "the task to wait for its next prompt");
    }

    [Fact]
    public async Task Task_WhenTheThreadIsResolved_IsDone()
    {
        await using var t = await ReviewerIsWorkingOnIt();

        await Resolve(t.W.App, t.W.Reviewer, t.Thread, "Rounding fixed");

        Assert.Equal("done", t.State);
    }

    [Fact]
    public async Task Task_RefusedByTheGrant_IsRefused()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");

        var thread = (await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding")).GetProperty("id").GetInt64();

        Assert.Equal("refused", w.App.Sql().ExecuteScalar<string>("SELECT state FROM tasks WHERE thread_id=@thread", new { thread }));
    }
}
