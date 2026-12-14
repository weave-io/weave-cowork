using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Request action: the canvas is open, its kind declares the action, and the input matches the action's schema; then
/// CanvasActionRequested is recorded in the action's own stream, and nothing else. Asks are for agents: a person's action doesn't ask.</summary>
public class RequestActionTests
{
    [Fact]
    public async Task RequestAction_ForAnActionTheKindDoesntDeclare_IsRefusedWithTheActionsItHas()
    {
        await using var r = await ReleaseThread.Opened();

        var (text, error) = await r.Act("rollback");

        Assert.Equal((true, "A release has no action called \"rollback\". Its actions: check, ship, hold, yank.", 0), (error, text, r.Count("CanvasActionRequested")));
    }

    [Fact]
    public async Task RequestAction_WithInputItsSchemaRefuses_RecordsNothing()
    {
        await using var r = await ReleaseThread.Opened();

        var (text, error) = await r.Act("ship", new { percent = 250 });

        Assert.Equal((true, 0), (error, r.Count("CanvasActionRequested")));
        Assert.StartsWith("That isn't what ship takes: /percent", text);
    }

    [Fact]
    public async Task RequestAction_OnAFrameKind_SaysToChangeItsStateInstead()
    {
        await using var r = await ReleaseThread.Opened();
        var (opened, _) = await McpCall.Tool(r.App, r.T.Token, "cowork_canvas_open", new { kind = "plan", input = new { name = "Q1 launch" } });

        var (text, error) = await r.Act("check", canvas: 2);

        Assert.Equal((true, "A plan has no actions: change its state with cowork_canvas_write instead."), (error, text));
    }

    [Fact]
    public async Task RequestAction_OnAClosedCanvas_IsRefused()
    {
        await using var r = await ReleaseThread.Opened();
        (await r.T.W.Rosa.Http.DeleteAsync($"/api/canvases/{ReleaseThread.Release}")).EnsureSuccessStatusCode();

        var (text, error) = await r.Act("check");

        Assert.Equal((true, "\"1.2.0\" is closed, so nothing runs on it."), (error, text));
    }

    [Fact]
    public async Task RequestAction_IsRecordedInTheActionsOwnStream_AndLeavesTheCanvasVersionAlone()
    {
        await using var r = await ReleaseThread.Opened();

        await r.Act("check");

        var e = Assert.Single(r.App.Events("CanvasActionRequested"));
        Assert.Equal(("canvas-action-1", 1, r.T.W.ResearcherId), (e.StreamId, e.Version, e.ActorId));
        Assert.Equal(1, (await PlanThread.Canvas(r.T.W.Rosa, ReleaseThread.Release)).GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task APersonsAction_DoesntAsk_AndRunsOnItsKind()
    {
        await using var r = await ReleaseThread.Opened();

        var res = await r.T.W.Rosa.Http.PostAsJsonAsync($"/api/canvases/{ReleaseThread.Release}/actions/ship", new { input = new { percent = 10 } });
        var action = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("actionId").GetInt64();

        await Wait.Until(() => r.StateOf(action) == "acted", "the action");
        Assert.Equal(0, r.Count("PermissionRequested"));
    }

    [Fact]
    public async Task APersonsAction_OnACanvasTheyDontSee_IsNotFound()
    {
        await using var r = await ReleaseThread.Opened();
        var outsider = await r.App.Join(r.T.W.Alex, "kim", "Kim");

        var res = await outsider.Http.PostAsJsonAsync($"/api/canvases/{ReleaseThread.Release}/actions/check", new { input = new { } });

        Assert.Equal((HttpStatusCode.NotFound, 0), (res.StatusCode, r.Count("CanvasActionRequested")));
    }
}
