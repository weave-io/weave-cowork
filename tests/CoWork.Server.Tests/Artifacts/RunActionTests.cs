using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Run action, the automation that works through Actions to run: Start action sends an allowed action to its kind once, however often
/// it's woken; an action whose canvas closed before it ran fails as closed.</summary>
public class RunActionTests
{
    [Fact]
    public async Task StartAction_SendsAnAllowedActionToItsKindOnce_HoweverOftenRunActionWakes()
    {
        await using var r = await ReleaseThread.Opened();
        var acting = r.Act("hold");
        await Wait.Until(() => r.StateOf(1) == "started", "the action to start");

        var run = r.App.Services.GetRequiredService<RunAction>();
        await Task.WhenAll(run.Once(), run.Once(), run.Once());
        r.Kind.Released.SetResult();
        await acting;

        Assert.Equal((1, 1), (r.Kind.Ran.Count, r.Count("CanvasActionStarted")));
    }

    [Fact]
    public async Task AnActionWhoseCanvasClosesBeforeItsAskIsAnswered_FailsAsClosed()
    {
        await using var r = await ReleaseThread.Opened();
        var acting = r.Act("ship");
        var post = await r.AskPost();
        (await r.T.W.Rosa.Http.DeleteAsync($"/api/canvases/{ReleaseThread.Release}")).EnsureSuccessStatusCode();

        await r.Answer(r.T.W.Rosa, post, "allow");

        var (text, error) = await acting;
        Assert.Equal((true, "closed"), (error, r.App.Sql().ExecuteScalar<string>("SELECT because FROM canvas_actions WHERE id=1")));
        Assert.Empty(r.Kind.Ran);
    }

    [Fact]
    public async Task RecordActionOutcome_ASecondTime_RecordsNothing()
    {
        await using var r = await ReleaseThread.Opened();
        await r.Act("check");

        var again = r.App.Services.GetRequiredService<CanvasActions>().Record(1, false, "late", "failed");

        Assert.Equal((false, 1, 0), (again, r.Count("CanvasActed"), r.Count("CanvasActionFailed")));
    }
}
