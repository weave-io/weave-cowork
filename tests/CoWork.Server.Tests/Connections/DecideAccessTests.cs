using System.Net;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// Decide access: whoever answers for the agent allows a repository for this task or denies it; a lead may also allow it for the project, which
/// makes it the project's standing access. The agent is told either way. Access ends with the task (the thread resolved), or when the connection
/// it came through is removed.
/// </summary>
public class DecideAccessTests
{
    /// <summary>Rosa's thread: the researcher asked for write access to lumen-labs/payments-api and ended its turn; the ask waits for Rosa.</summary>
    static async Task<(AccessWorld W, ResearcherThread T, long Ask)> AnAskForPaymentsApi(Func<TeamAgentWorld, Person>? who = null)
    {
        var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(who ?? (x => x.Rosa));
        await w.RequestAccess(t, "lumen-labs/payments-api");
        await t.Box.End();
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
        return (w, t, w.LastAsk());
    }

    /// <summary>Rosa allowed the researcher write access to lumen-labs/payments-api for this task, and the researcher has been told: its new turn
    /// is open. Tools that work only in a turn (resolving the thread) can be called from here; just after AccessGranted they can't yet, because
    /// the turn that gives the agent the news opens after the grant is recorded.</summary>
    static async Task<(AccessWorld W, ResearcherThread T)> WriteAccessToPaymentsApiTheResearcherWasToldOf()
    {
        var (w, t, ask) = await AnAskForPaymentsApi();
        await w.Answer(w.W.Rosa, ask, "task");
        await t.Box.NextDelivery();
        return (w, t);
    }

    [Fact]
    public async Task Answer_AllowForThisTask_GrantsWriteAccessUntilTheTaskEnds()
    {
        var (w, _, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        await w.Answer(w.W.Rosa, ask, "task");

        var granted = await w.Recorded("AccessGranted");
        Assert.Equal(("lumen-labs/payments-api", "write", "asked", "task", w.W.Rosa.Id), (granted.Str("resource"), granted.Str("level"), granted.Str("because"), granted.Str("scope"), granted.ActorId));
    }

    [Fact]
    public async Task Answer_AllowForThisTask_TellsTheAgentToTryAgain()
    {
        var (w, t, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        await w.Answer(w.W.Rosa, ask, "task");

        Assert.Contains("Rosa allowed write access to lumen-labs/payments-api for this task. Try again.", (await t.Box.NextDelivery()).Text);
    }

    [Fact]
    public async Task Answer_AllowForThisTask_SendsNothingToTheRunnerAsAPermissionAnswer()
    {
        var (w, t, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        await w.Answer(w.W.Rosa, ask, "task");
        await t.Box.NextDelivery();

        Assert.False(t.Box.Answers.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Answer_Deny_RefusesAccess()
    {
        var (w, _, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        await w.Answer(w.W.Rosa, ask, "deny");

        Assert.Equal("denied", (await w.Recorded("AccessRefused")).Str("because"));
    }

    [Fact]
    public async Task Answer_Deny_TellsTheAgent()
    {
        var (w, t, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        await w.Answer(w.W.Rosa, ask, "deny");

        Assert.Contains("Rosa denied write access to lumen-labs/payments-api.", (await t.Box.NextDelivery()).Text);
    }

    [Fact]
    public async Task Answer_AllowForTheProject_ByAContributor_IsRefused()
    {
        var (w, _, ask) = await AnAskForPaymentsApi();
        await using var _w = w;

        var r = await w.Answer(w.W.Rosa, ask, "project");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Answer_AllowForTheProject_ByALead_AddsTheRepositoryToTheProject()
    {
        var (w, _, ask) = await AnAskForPaymentsApi(x => x.Alex);
        await using var _w = w;

        (await w.Answer(w.W.Alex, ask, "project")).EnsureSuccessStatusCode();

        await w.Recorded("AccessGranted");
        Assert.Equal("https://github.com/lumen-labs/payments-api", w.App.Events("WorkspaceAdded")[^1].Str("url"));
    }

    [Fact]
    public async Task Answer_AllowForTheProject_ByALead_MakesItStandingAccessForTheNextThread()
    {
        var (w, _, ask) = await AnAskForPaymentsApi(x => x.Alex);
        await using var _w = w;
        (await w.Answer(w.W.Alex, ask, "project")).EnsureSuccessStatusCode();
        await w.Recorded("AccessGranted");
        var next = await w.ThreadStartedBy(x => x.Sam, "@researcher and the webhook too");

        await w.RequestAccess(next, "lumen-labs/payments-api");

        Assert.Equal("standing", w.App.Events("AccessGranted")[^1].Str("because"));
    }

    [Fact]
    public async Task ResolveThread_WithAccessGranted_EndsIt()
    {
        var (w, t) = await WriteAccessToPaymentsApiTheResearcherWasToldOf();
        await using var _w = w;

        await McpCall.Tool(w.App, t.Token, "cowork_resolve_thread", new { summary = "Refunds round per line now." });

        Assert.Equal("lumen-labs/payments-api", Assert.Single((await w.Recorded("AccessEnded")).Data.GetProperty("resources").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task ResolveThread_WithAccessGranted_SaysInTheThreadThatItEnded()
    {
        var (w, t) = await WriteAccessToPaymentsApiTheResearcherWasToldOf();
        await using var _w = w;

        await McpCall.Tool(w.App, t.Token, "cowork_resolve_thread", new { summary = "Refunds round per line now." });

        var ended = (await w.Recorded("AccessEnded")).Long("postId");
        Assert.Equal("researcher's access ended with the task: lumen-labs/payments-api", w.App.Sql().ExecuteScalar<string>("SELECT body FROM posts WHERE id=@ended", new { ended }));
    }

    [Fact]
    public async Task RequestAccess_InAThreadReopenedAfterItsAccessEnded_AsksAgain()
    {
        var (w, t) = await WriteAccessToPaymentsApiTheResearcherWasToldOf();
        await using var _w = w;
        await McpCall.Tool(w.App, t.Token, "cowork_resolve_thread", new { summary = "Refunds round per line now." });
        await w.Recorded("AccessEnded");
        (await w.W.Rosa.Http.PostAsync($"/api/threads/{t.Thread}/reopen", null)).EnsureSuccessStatusCode();

        await w.RequestAccess(t, "lumen-labs/payments-api");

        Assert.Equal(2, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task RequestAccess_InAResolvedThread_IsRefused()
    {
        await using var w = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await w.ThreadStartedBy(x => x.Rosa);
        await McpCall.Tool(w.App, t.Token, "cowork_resolve_thread", new { summary = "Refunds round per line now." });

        var (text, error) = await w.RequestAccess(t, "lumen-labs/checkout-app");

        Assert.Equal((true, "This thread is resolved, so its task is over: there's no access to ask for until someone reopens it."), (error, text));
    }

    [Fact]
    public async Task Disconnect_WithAccessGrantedThroughIt_EndsTheAccess()
    {
        var (w, _, ask) = await AnAskForPaymentsApi();
        await using var _w = w;
        await w.Answer(w.W.Rosa, ask, "task");
        await w.Recorded("AccessGranted");

        await w.W.Alex.Http.DeleteAsync($"/api/connections/{w.ConnectionId}");

        Assert.Equal("disconnected", (await w.Recorded("AccessEnded")).Str("because"));
    }
}
