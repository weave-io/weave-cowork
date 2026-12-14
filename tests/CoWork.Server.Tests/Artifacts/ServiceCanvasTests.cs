using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A service kind's canvas: its service gives its state (Open, then PushState, each a Change canvas state as the service, with the
/// version check a person's change has) and carries out its actions (Act once, then Outcome: Record action outcome). People and agents change
/// it only through its actions. An action waits while its service is away.</summary>
public class ServiceCanvasTests
{
    [Fact]
    public async Task OpenCanvas_OfAServiceKind_TakesTheStateItsServiceGives_AsTheService()
    {
        await using var t = await TrackerThread.Opened();

        await Wait.Until(() => t.Version == 2, "the service's state");

        Assert.Equal(("open", "tracker"), ((string?)t.State?["status"], t.App.Sql().ExecuteScalar<string>("SELECT by_service FROM canvas_versions WHERE canvas_id=1 AND version=2")));
    }

    [Fact]
    public async Task APersonsChange_ToAServiceKindsState_IsRefused()
    {
        await using var t = await TrackerThread.Opened();
        await Wait.Until(() => t.Version == 2, "the service's state");

        var res = await PlanThread.Patch(t.T.W.Rosa, new[] { new { op = "replace", path = "/status", value = "closed" } }, ifVersion: 2, canvas: TrackerThread.Issue);

        Assert.Equal((HttpStatusCode.BadRequest, "An issue's state comes from tracker-service: change it through its actions (cowork_canvas_act)."),
            (res.StatusCode, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));
    }

    [Fact]
    public async Task PushState_AgainstAStaleVersion_IsRefusedWithTheVersionNow()
    {
        await using var t = await TrackerThread.Opened();
        await Wait.Until(() => t.Version == 2, "the service's state");

        var pushed = await t.Service.Push(TrackerThread.Issue, [new JsonObject { ["op"] = "replace", ["path"] = "/comments", ["value"] = 3 }], ifVersion: 1);

        Assert.Equal((false, true, 2), (pushed.Ok, pushed.Stale, pushed.Version));
    }

    [Fact]
    public async Task CanvasAct_OnAServiceKind_GoesToItsService_AndReturnsWhatItAnswered()
    {
        await using var t = await TrackerThread.Opened();

        var (text, error) = await t.Act("comment", new { text = "Fixed in 1.2.0." });

        var act = await FakeTrackerService.Next(t.Service.Acts);
        Assert.Equal(("comment", "Fixed in 1.2.0.", "researcher"), (act.Action, act.Input.GetProperty("text").GetString(), act.By?.Handle));
        Assert.Equal(("Done: comment on \"Issue 7\" (canvas 1, action 1). Commented.", false), (text, error));
    }

    [Fact]
    public async Task CanvasAct_ThatAsks_ReachesTheServiceOnlyOnceAllowed_WithWhoAllowedIt()
    {
        await using var t = await TrackerThread.Opened();
        var acting = t.Act("close");
        var post = (long)await Wait.For<object>(() => t.App.Sql().ExecuteScalar<long?>("SELECT ask_post_id FROM canvas_actions WHERE id=1"), "the ask");
        Assert.False(t.Service.Acts.Reader.TryPeek(out _));

        (await t.T.W.Rosa.Http.PostAsJsonAsync($"/api/posts/{post}/answer", new { optionId = "allow" })).EnsureSuccessStatusCode();

        var act = await FakeTrackerService.Next(t.Service.Acts);
        Assert.Equal(("Rosa", "Done: close on \"Issue 7\" (canvas 1, action 1). Closed the issue."), (act.AllowedBy?.Name, (await acting).Text));
        Assert.Equal("closed", (string?)t.State?["status"]);
    }

    [Fact]
    public async Task CanvasAct_SentBeforeTheServicesOpenStateWasRecorded_EndsWithTheStateItsServicePushed()
    {
        var openAnswered = new TaskCompletionSource();
        await using var t = await TrackerThread.Opened(holdOpen: openAnswered);
        t.Service.HoldActing = new TaskCompletionSource();
        var acting = t.Act("close");
        var post = (long)await Wait.For<object>(() => t.App.Sql().ExecuteScalar<long?>("SELECT ask_post_id FROM canvas_actions WHERE id=1"), "the ask");
        (await t.T.W.Rosa.Http.PostAsJsonAsync($"/api/posts/{post}/answer", new { optionId = "allow" })).EnsureSuccessStatusCode();
        Assert.Equal(1, (await FakeTrackerService.Next(t.Service.Acts)).Canvas.GetProperty("version").GetInt32());
        openAnswered.SetResult();
        await Wait.Until(() => t.Version == 2, "the service's state");

        t.Service.HoldActing.SetResult();
        var (_, error) = await acting;

        Assert.Equal(("closed", false), ((string?)t.State?["status"], error));
    }

    [Fact]
    public async Task TheServicesAnswerToOpen_ArrivingAfterItPushedANewerState_DoesntUndoIt()
    {
        var openAnswered = new TaskCompletionSource();
        await using var t = await TrackerThread.Opened(holdOpen: openAnswered);
        await FakeTrackerService.Next(t.Service.Opens);
        var services = t.App.Services.GetRequiredService<CanvasServices>();
        var opening = services.Open(services.KindOf(TrackerPackage.Id)!, TrackerThread.Issue);
        await FakeTrackerService.Next(t.Service.Opens);
        var pushed = await t.Service.Push(TrackerThread.Issue, [new JsonObject { ["op"] = "replace", ["path"] = "", ["value"] = new JsonObject { ["title"] = "Refunds round per line (#7)", ["status"] = "closed", ["comments"] = 2 } }], ifVersion: 1);
        Assert.True(pushed.Ok, pushed.Problem);

        openAnswered.SetResult();
        await opening;

        Assert.Equal((2, "closed"), (t.Version, (string?)t.State?["status"]));
    }

    [Fact]
    public async Task AnAction_WhileItsServiceIsAway_WaitsAndRunsWhenItsBack()
    {
        await using var t = await TrackerThread.Opened(settings: new Dictionary<string, string> { ["COWORK_CANVAS_ACT_WAIT_SECONDS"] = "1" });
        await Wait.Until(() => t.Version == 2, "the service's state");
        await t.Service.Stop();

        var (text, _) = await t.Act("comment", new { text = "Fixed in 1.2.0." });
        Assert.StartsWith("comment on \"Issue 7\" (canvas 1, action 1) waits for tracker-service, which isn't connected.", text);

        await t.Service.Connect();
        await Wait.Until(() => t.App.Sql().ExecuteScalar<string>("SELECT state FROM canvas_actions WHERE id=1") == "acted", "the action, once the service is back");
    }

    [Fact]
    public async Task AnActionTheServiceWasCarryingOut_WhenItDrops_FailsAsGone()
    {
        await using var t = await TrackerThread.Opened();
        t.Service.Answer = false;
        var acting = t.Act("comment", new { text = "Fixed in 1.2.0." });
        await FakeTrackerService.Next(t.Service.Acts);

        await t.Service.Stop();

        var (text, error) = await acting;
        Assert.Equal((true, "comment on \"Issue 7\" (canvas 1, action 1) failed: tracker-service went away while it ran: read the canvas to see whether it happened."), (error, text));
    }

    [Fact]
    public async Task TheServiceConnectingAgain_IsAskedForEveryOpenCanvasesState()
    {
        await using var t = await TrackerThread.Opened();
        await FakeTrackerService.Next(t.Service.Opens);
        await t.Service.Stop();
        t.Service.State = _ => new JsonObject { ["title"] = "Refunds round per line (#7)", ["status"] = "closed", ["comments"] = 4 };

        await t.Service.Connect();

        await Wait.Until(() => (string?)t.State?["status"] == "closed", "the state the service has now");
    }

    [Fact]
    public async Task CloseCanvas_OfAServiceKind_TellsItsService()
    {
        await using var t = await TrackerThread.Opened();

        (await t.T.W.Rosa.Http.DeleteAsync($"/api/canvases/{TrackerThread.Issue}")).EnsureSuccessStatusCode();

        Assert.Equal(TrackerThread.Issue, (await FakeTrackerService.Next(t.Service.Closes)).CanvasId);
    }

    [Fact]
    public async Task TheCanvasView_SaysTheVersionsTheServiceMade_AndThatPeopleCantWriteIt()
    {
        await using var t = await TrackerThread.Opened();
        await Wait.Until(() => t.Version == 2, "the service's state");

        var view = await PlanThread.Canvas(t.T.W.Rosa, TrackerThread.Issue);

        Assert.Equal(("tracker-service", false), (view.GetProperty("byService").GetString(), view.GetProperty("can").GetProperty("write").GetBoolean()));
    }
}
