using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Runners;

/// <summary>A runner speaks for its agent only in a thread where the server delivered the agent a message and the turn is still open: it may
/// stream, ask and show there, and nowhere else. Anything else is refused: nothing is posted, and the runner is told why.</summary>
public class OpenTurnBoundaryTests
{
    /// <summary>Alex's personal agent helper is connected; Rosa has a private #rosa-notes (Alex and helper aren't in it) with a thread.</summary>
    sealed record RosasPrivateThread(TestApp App, FakeRunner Helper, long Thread) : IAsyncDisposable
    {
        public static async Task<RosasPrivateThread> WithHelperConnected()
        {
            var app = new TestApp();
            var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
            var helper = await FakeRunner.Enrol(app, alex, "helper");
            await helper.Connect();
            var notes = await rosa.Channel("rosa-notes", priv: true);
            var thread = (await rosa.Post(notes, "Salary bands for next year")).GetProperty("id").GetInt64();
            await rosa.Post(notes, "Draft attached.", thread);
            return new RosasPrivateThread(app, helper, thread);
        }

        public int PostsByHelper() => App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@Thread AND author_id=@a", new { Thread, a = Helper.AgentId });
        public async ValueTask DisposeAsync() { await Helper.DisposeAsync(); App.Dispose(); }
    }

    static PermissionRequestMsg AskToRun(long thread) => new(thread, "req1", "run git log -3", new[] { new PermissionOption("allow", "Allow once", "allow_once") });

    /// <summary>Alex asked reviewer in #checkout-app; reviewer's runner got the message and ended its turn.</summary>
    static async Task<(PersonalAgentWorld W, long Thread)> ReviewersTurnEnded()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Hello.");
        await w.Reviewer.End(thread);
        return (w, thread);
    }

    static int PostsBy(TestApp app, long thread, long agent) =>
        app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@thread AND author_id=@agent", new { thread, agent });

    [Fact]
    public async Task Stream_IntoAThreadItsAgentWasNeverAskedIn_PostsNothing()
    {
        await using var r = await RosasPrivateThread.WithHelperConnected();

        await Record.ExceptionAsync(() => r.Helper.Say(r.Thread, "INJECTED by helper"));

        Assert.Equal(0, r.PostsByHelper());
    }

    [Fact]
    public async Task Stream_IntoAThreadItsAgentWasNeverAskedIn_TellsTheRunnerItIsRefused()
    {
        await using var r = await RosasPrivateThread.WithHelperConnected();

        var refused = await Record.ExceptionAsync(() => r.Helper.Say(r.Thread, "INJECTED by helper"));

        Assert.IsType<HubException>(refused);
    }

    /// <summary>The end of a turn that never started doesn't pass the mentions in it on to other agents either.</summary>
    [Fact]
    public async Task TurnEnded_InAThreadItsAgentWasNeverAskedIn_StoresNoTurnEnd()
    {
        await using var r = await RosasPrivateThread.WithHelperConnected();

        await Record.ExceptionAsync(() => r.Helper.End(r.Thread));

        Assert.Empty(r.App.Events("TurnEnded"));
    }

    [Fact]
    public async Task RequestPermission_InAThreadItsAgentWasNeverAskedIn_AsksNoOne()
    {
        await using var r = await RosasPrivateThread.WithHelperConnected();

        await Record.ExceptionAsync(() => r.Helper.Conn!.InvokeAsync("RequestPermission", AskToRun(r.Thread)));

        Assert.Empty(r.App.Events("PermissionRequested"));
    }

    [Fact]
    public async Task RequestPermission_InAThreadItsAgentWasNeverAskedIn_TellsTheRunnerItIsRefused()
    {
        await using var r = await RosasPrivateThread.WithHelperConnected();

        var refused = await Record.ExceptionAsync(() => r.Helper.Conn!.InvokeAsync("RequestPermission", AskToRun(r.Thread)));

        Assert.IsType<HubException>(refused);
    }

    [Fact]
    public async Task Stream_AfterTheTurnEnded_PostsNothing()
    {
        var (w, thread) = await ReviewersTurnEnded();
        await using var world = w;
        var before = PostsBy(w.App, thread, w.Reviewer.AgentId);

        await Record.ExceptionAsync(() => w.Reviewer.Say(thread, " And one more thing."));

        Assert.Equal(before, PostsBy(w.App, thread, w.Reviewer.AgentId));
    }

    [Fact]
    public async Task RequestPermission_AfterTheTurnEnded_AsksNoOne()
    {
        var (w, thread) = await ReviewersTurnEnded();
        await using var world = w;

        await Record.ExceptionAsync(() => w.Reviewer.Conn!.InvokeAsync("RequestPermission", AskToRun(thread)));

        Assert.Empty(w.App.Events("PermissionRequested"));
    }

    /// <summary>A sandbox's thread token is for its own thread, and even there only while the agent's turn is open.</summary>
    [Fact]
    public async Task SandboxStream_AfterTheTurnEnded_PostsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher what does finance want?");
        await t.Box.Say("Partial refunds.");
        await t.Box.End();
        var before = PostsBy(t.W.App, t.Thread, t.W.ResearcherId);

        await Record.ExceptionAsync(() => t.Box.Say(" Also, the budget."));

        Assert.Equal(before, PostsBy(t.W.App, t.Thread, t.W.ResearcherId));
    }

    [Fact]
    public async Task ResolveThread_AfterTheTurnEnded_IsRefused()
    {
        var (w, thread) = await ReviewersTurnEnded();
        await using var world = w;

        var (_, error) = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_resolve_thread", new { summary = "Nothing to do." }, thread);

        Assert.True(error);
    }

    [Fact]
    public async Task ResolveThread_AfterTheTurnEnded_StoresNoOutcome()
    {
        var (w, thread) = await ReviewersTurnEnded();
        await using var world = w;

        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_resolve_thread", new { summary = "Nothing to do." }, thread);

        Assert.Empty(w.App.Events("ThreadResolved"));
    }

    [Fact]
    public async Task Show_AfterTheTurnEnded_DoesNotAskTheRunnerForTheFile()
    {
        var (w, thread) = await ReviewersTurnEnded();
        await using var world = w;

        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_show", new { path = "notes.md" }, thread);

        Assert.False(w.Reviewer.Collects.Reader.TryRead(out _));
    }
}
