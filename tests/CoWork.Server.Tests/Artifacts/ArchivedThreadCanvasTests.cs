using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A canvas in an archived thread is read only, whatever its kind: its history stays as it ended. Nobody changes its state (a person's
/// patch, an agent's cowork_canvas_write, its canvas service's push), runs an action on it, closes it, or opens a new canvas in the thread; each
/// is refused (409) and records nothing. The canvas says it's archived, and that it can't be written. (A shared kind's canvas, a document's or a
/// whiteboard's, is refused the same way: DocumentToolsTests, WhiteboardCanvasTests.)</summary>
public class ArchivedThreadCanvasTests
{
    static readonly JsonNode TickTaxRounding = JsonNode.Parse("""[{"op":"replace","path":"/steps/1/done","value":true}]""")!;

    static int Count(ResearcherThread t, string type) => t.W.App.Events(type).Count;

    static T Command<T>(ResearcherThread t) where T : notnull => t.W.App.Services.GetRequiredService<T>();

    [Fact]
    public async Task ChangeState_ByAPerson_WhenTheThreadIsArchived_IsRefusedAndRecordsNothing()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Archive();

        var r = await Tick(t.W.Rosa, step: 1, ifVersion: 1);

        Assert.Equal((HttpStatusCode.Conflict, "\"Q1 launch\" is read only: its thread is archived.", 0),
            (r.StatusCode, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), Count(t, "CanvasStateChanged")));
    }

    [Fact]
    public async Task ChangeState_ByTheAgent_WhenTheThreadIsArchived_IsRefusedAndRecordsNothing()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Archive();

        var refused = Assert.Throws<CanvasRefusedException>(() => Command<Canvases>(t).ChangeState(Q1Launch, new CanvasActor(t.W.ResearcherId), TickTaxRounding, 1));

        Assert.Equal((409, 0), (refused.Status, Count(t, "CanvasStateChanged")));
    }

    [Fact]
    public async Task RequestAction_ByAPerson_WhenTheThreadIsArchived_IsRefusedAndRecordsNothing()
    {
        await using var r = await ReleaseThread.Opened();
        await r.T.Archive();

        var res = await r.T.W.Rosa.Http.PostAsJsonAsync($"/api/canvases/{ReleaseThread.Release}/actions/check", new { input = new { } });

        Assert.Equal((HttpStatusCode.Conflict, 0), (res.StatusCode, r.Count("CanvasActionRequested")));
    }

    [Fact]
    public async Task RequestAction_ByTheAgent_WhenTheThreadIsArchived_IsRefused()
    {
        await using var r = await ReleaseThread.Opened();
        await r.T.Archive();

        var refused = Assert.Throws<CanvasRefusedException>(() => Command<CanvasActions>(r.T).Request(ReleaseThread.Release, new CanvasActor(r.T.W.ResearcherId), "check", new JsonObject()));

        Assert.Equal("\"1.2.0\" is read only: its thread is archived.", refused.Message);
    }

    [Fact]
    public async Task CloseCanvas_WhenTheThreadIsArchived_IsRefusedAndTheCanvasStaysOpen()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Archive();

        var r = await t.W.Rosa.Http.DeleteAsync($"/api/canvases/{Q1Launch}");

        Assert.Equal((HttpStatusCode.Conflict, 0), (r.StatusCode, Count(t, "CanvasClosed")));
    }

    [Fact]
    public async Task OpenCanvas_WhenTheThreadIsArchived_IsRefused()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Archive();

        var refused = Assert.Throws<CanvasRefusedException>(() =>
            Command<Canvases>(t).Open(t.Thread, new CanvasActor(t.W.ResearcherId), "plan", new JsonObject { ["name"] = "Retro" }));

        Assert.Equal((409, 1), (refused.Status, Count(t, "CanvasOpened")));
    }

    [Fact]
    public async Task PushState_WhenTheThreadIsArchived_IsRefusedAndNotStale()
    {
        await using var t = await TrackerThread.Opened();
        await Wait.Until(() => t.Version == 2, "the service's state");
        await t.T.Archive();

        var pushed = await t.Service.Push(TrackerThread.Issue, [new JsonObject { ["op"] = "replace", ["path"] = "/comments", ["value"] = 3 }], ifVersion: 2);

        Assert.Equal((false, false, 2), (pushed.Ok, pushed.Stale, t.Version));
    }

    [Fact]
    public async Task TheCanvas_OfAPlanInAnArchivedThread_SaysItCantBeWrittenAndWhy()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await t.Archive();

        var plan = await Canvas(t.W.Sam);

        Assert.Equal((false, true), (plan.GetProperty("can").GetProperty("write").GetBoolean(), plan.GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task TheCanvas_OfAPlanInAnOpenThread_IsWrittenByEveryoneWhoSeesIt()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var plan = await Canvas(t.W.Sam);

        Assert.Equal((true, false), (plan.GetProperty("can").GetProperty("write").GetBoolean(), plan.GetProperty("archived").GetBoolean()));
    }
}
