using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Open canvas, through cowork_canvas_open: a canvas gets its own stream, canvas-{id}; the same key in a thread is the same canvas; what
/// a kind doesn't take is refused and nothing is recorded.</summary>
public class OpenCanvasTests
{
    static IReadOnlyList<StoredEvent> Opened(ResearcherThread t) => t.W.App.Events("CanvasOpened");

    [Fact]
    public async Task Open_APlan_RecordsCanvasOpenedAsVersionOneOfItsOwnStream()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var e = Assert.Single(Opened(t));

        Assert.Equal(("canvas-1", 1, "plan", "Q1 launch"), (e.StreamId, e.Version, e.Str("kind"), e.Str("key")));
    }

    [Fact]
    public async Task Open_APlan_TellsTheAgentItsCanvasAndVersion()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan for the Q1 launch");

        var (text, _) = await OpenQ1Launch(t);

        Assert.StartsWith("Opened plan \"Q1 launch\" beside this thread: canvas 1, version 1.", text);
    }

    [Fact]
    public async Task Open_ByAnAgentInItsTurn_IsForWhoeverStartedTheThread()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var e = Opened(t)[0];

        Assert.Equal((t.W.ResearcherId, t.W.Rosa.Id), (e.ActorId, e.OnBehalfOf));
    }

    [Fact]
    public async Task Open_WithTheSameNameAgain_RecordsNoSecondCanvas()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, error) = await OpenQ1Launch(t, new { steps = Array.Empty<object>() });

        Assert.Equal((false, 1), (error, Opened(t).Count));
        Assert.StartsWith("There's already a plan \"Q1 launch\" open in this thread with the same key: canvas 1, at version 1. Nothing changed.", text);
    }

    [Fact]
    public async Task Open_WithoutAState_StartsWithThePlansEmptyState()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");

        await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "plan", input = new { name = "Q2" } });

        Assert.Equal("""{"steps":[]}""", t.W.App.Sql().ExecuteScalar<string>("SELECT state FROM canvases WHERE id=1"));
    }

    [Fact]
    public async Task Open_InputThatIsntThePlans_IsRefusedAndRecordsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "plan", input = new { title = "Q1 launch" } });

        Assert.Equal((true, "That isn't what a plan opens with: the value: needs \"name\".", 0), (error, text, Opened(t).Count));
    }

    [Fact]
    public async Task Open_AStateThatIsntAPlans_IsRefusedAndRecordsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");

        var (text, error) = await OpenQ1Launch(t, new { steps = new[] { new { text = "Tax rounding" } } });

        Assert.Equal((true, "That isn't a state a plan can have: /steps/0: needs \"done\".", 0), (error, text, Opened(t).Count));
    }

    [Fact]
    public async Task Open_AKindNobodyDeclared_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a board");

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "board", input = new { name = "Launch" } });

        Assert.Equal((true, "There's no canvas kind called \"board\". cowork_canvas_kinds lists the kinds this thread may open."), (error, text));
    }

    [Fact]
    public async Task Open_AnArtifact_IsRefusedForCoworkShow()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report");

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "artifact", input = new { path = "reports/a.html" } });

        Assert.Equal((true, "An artifact isn't opened as a canvas: write the file in your workspace and show it with cowork_show."), (error, text));
    }

    [Fact]
    public async Task Open_OutsideTheAgentsTurn_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");
        await t.Box.End();
        await Wait.Until(() => t.W.App.Events("TurnEnded").Count == 1, "the turn to end");

        var (_, error) = await OpenQ1Launch(t);

        Assert.Equal((true, 0), (error, Opened(t).Count));
    }

    [Fact]
    public async Task Kinds_ListsPlanWithItsSchemasForTheAgent()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");

        var (text, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_kinds", new { });

        Assert.Contains("plan: Plan. A checklist that you and the people in this thread tick together", text);
        Assert.Contains("state schema: {", text);
    }

    [Fact]
    public async Task Kinds_LeavesOutTheArtifactKind()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan");

        var (text, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_kinds", new { });

        Assert.DoesNotContain("\nartifact:", text);
    }

    [Fact]
    public async Task Rebuild_ThePlanAfterChanges_IsTheSameCanvasState()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();
        var before = t.W.App.Sql().QueryFirst<(string State, int Version)>("SELECT state, version FROM canvases WHERE id=1");

        t.W.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, t.W.App.Sql().QueryFirst<(string State, int Version)>("SELECT state, version FROM canvases WHERE id=1"));
    }
}
