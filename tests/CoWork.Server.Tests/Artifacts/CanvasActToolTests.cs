using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>cowork_canvas_act: the agent's Request action, which then waits on Actions to run for the outcome. One declared with asks waits
/// for whoever answers for the agent (Rosa, who started the thread, for the researcher team agent) through the ask every other ask uses; if
/// it's still waiting when the time runs out, the tool says so and the action runs without the agent.</summary>
public class CanvasActToolTests
{
    [Fact]
    public async Task CanvasAct_ForAnActionThatDoesntAsk_ReturnsWhatTheKindAnswered()
    {
        await using var r = await ReleaseThread.Opened();

        var (text, error) = await r.Act("check");

        Assert.Equal((false, "Done: check on \"1.2.0\" (canvas 1, action 1). 3 checks passed."), (error, text));
    }

    [Fact]
    public async Task CanvasAct_ForAnActionThatAsks_AsksWhoeverAnswersForTheAgent_BeforeTheKindRuns()
    {
        await using var r = await ReleaseThread.Opened();

        var acting = r.Act("ship", new { percent = 10 });
        var card = r.AskCard(await r.AskPost());

        Assert.Equal(("canvas-action", r.T.W.Rosa.Id, "pending"), (card.GetProperty("about").GetString(), card.GetProperty("ownerId").GetInt64(), card.GetProperty("status").GetString()));
        Assert.Empty(r.Kind.Ran);
        await r.Answer(r.T.W.Rosa, await r.AskPost(), "deny");
        await acting;
    }

    [Fact]
    public async Task CanvasAct_WhenTheAskIsAllowed_RunsTheActionAndReturnsItsOutcome()
    {
        await using var r = await ReleaseThread.Opened();
        var acting = r.Act("ship", new { percent = 10 });

        (await r.Answer(r.T.W.Rosa, await r.AskPost(), "allow")).EnsureSuccessStatusCode();

        Assert.Equal(("Done: ship on \"1.2.0\" (canvas 1, action 1). Shipped 10% of checkout.", false), await acting);
    }

    [Fact]
    public async Task CanvasAct_WhenTheAskIsDenied_SaysWhoDeniedIt_AndTheKindNeverRuns()
    {
        await using var r = await ReleaseThread.Opened();
        var acting = r.Act("ship");

        (await r.Answer(r.T.W.Rosa, await r.AskPost(), "deny")).EnsureSuccessStatusCode();

        Assert.Equal(("Rosa denied ship on \"1.2.0\" (canvas 1, action 1). Don't ask for it again in this thread; say what you'd do instead.", true), await acting);
        Assert.Empty(r.Kind.Ran);
    }

    [Fact]
    public async Task CanvasAct_WhenTheAskIsStillOpenAtTheTimeLimit_SaysWhomItWaitsFor()
    {
        await using var r = await ReleaseThread.Opened(new Dictionary<string, string> { ["COWORK_CANVAS_ACT_WAIT_SECONDS"] = "1" });

        var (text, error) = await r.Act("ship");

        Assert.False(error);
        Assert.StartsWith("ship on \"1.2.0\" (canvas 1, action 1) waits for Rosa to allow it. It runs once they do, without you", text);
    }

    [Fact]
    public async Task AnActionAllowedAfterTheToolGaveUp_StillRuns()
    {
        await using var r = await ReleaseThread.Opened(new Dictionary<string, string> { ["COWORK_CANVAS_ACT_WAIT_SECONDS"] = "1" });
        await r.Act("ship");

        (await r.Answer(r.T.W.Rosa, await r.AskPost(), "allow")).EnsureSuccessStatusCode();

        await Wait.Until(() => r.StateOf(1) == "acted", "the action");
    }

    [Fact]
    public async Task CanvasAct_WhenTheKindRefuses_SaysWhy()
    {
        await using var r = await ReleaseThread.Opened();

        var (text, error) = await r.Act("yank");

        Assert.Equal((true, "yank on \"1.2.0\" (canvas 1, action 1) failed: A release that shipped can't be yanked."), (error, text));
    }

    [Fact]
    public async Task CanvasAct_OutsideTheAgentsTurn_IsRefused()
    {
        await using var r = await ReleaseThread.Opened();
        await r.T.Box.End();
        await Wait.Until(() => r.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn's end");

        var (text, error) = await r.Act("check");

        Assert.True(error);
        Assert.StartsWith("cowork_canvas_act works only during researcher's turn", text);
    }

    [Fact]
    public async Task TheAsksCard_SaysWhatTheActionCameTo()
    {
        await using var r = await ReleaseThread.Opened();
        var acting = r.Act("ship", new { percent = 10 });
        var post = await r.AskPost();

        await r.Answer(r.T.W.Rosa, post, "allow");
        await acting;

        var card = r.AskCard(post);
        Assert.Equal(("acted", "Shipped 10% of checkout."), (card.GetProperty("outcome").GetString(), card.GetProperty("outcomeText").GetString()));
    }

    [Fact]
    public async Task CanvasKinds_ListsEachKindsActions_AndWhichAsk()
    {
        await using var r = await ReleaseThread.Opened();

        var (text, _) = await McpCall.Tool(r.App, r.T.Token, "cowork_canvas_kinds", new { });

        Assert.Contains("action ship (asks whoever answers for you first): Ship the release to everyone.", text);
        Assert.Contains("action check: Run the release's checks.", text);
    }

    [Fact]
    public async Task CanvasRead_ListsTheCanvasesLatestActions()
    {
        await using var r = await ReleaseThread.Opened();
        await r.Act("check");

        var (text, _) = await PlanThread.Read(r.T, ReleaseThread.Release);

        Assert.Contains("- action 1, check, by researcher (you): done. 3 checks passed.", text);
    }
}
