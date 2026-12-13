using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A canvas of a package's kind, once the package is off in the project or removed from the server: it can't be opened, and canvases
/// already open keep their last state, read-only, still drawn by the package's page.</summary>
public class RemovedPackageCanvasTests
{
    /// <summary>Alex installs Board and turns it on in Checkout app; researcher opens the board "Launch" (canvas 1) in Rosa's thread.</summary>
    static async Task<ResearcherThread> ALaunchBoardInRosasThread()
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a board for the launch");
        (await Install(t.W.Alex, ABoard())).EnsureSuccessStatusCode();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/canvas-packages/board", new { enabled = true })).EnsureSuccessStatusCode();
        var (text, error) = await OpenLaunch(t);
        Assert.False(error, text);
        return t;
    }

    static Task<(string Text, bool Error)> OpenLaunch(ResearcherThread t) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "board", input = new { name = "Launch" } });

    static object ACard => new[] { new { op = "add", path = "/cards/-", value = new { id = "c1", text = "Price page copy", column = "todo" } } };

    [Fact]
    public async Task OpenCanvas_OfAnEnabledPackagesKind_OpensIt()
    {
        await using var t = await ALaunchBoardInRosasThread();

        var board = await PlanThread.Canvas(t.W.Rosa, 1);

        Assert.Equal("board", board.GetProperty("kind").GetString());
    }

    [Fact]
    public async Task OpenCanvas_OfAKindTheLeadTurnedOff_IsRefused()
    {
        await using var t = await ALaunchBoardInRosasThread();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/canvas-packages/board", new { enabled = false })).EnsureSuccessStatusCode();

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "board", input = new { name = "Retro" } });

        Assert.True(error);
        Assert.Contains("isn't enabled in this thread's project", text);
    }

    [Fact]
    public async Task ChangeState_OnACanvasOfARemovedPackage_IsRefusedAsReadOnly()
    {
        await using var t = await ALaunchBoardInRosasThread();
        (await Remove(t.W.Alex)).EnsureSuccessStatusCode();

        var res = await PlanThread.Patch(t.W.Rosa, ACard, ifVersion: 1, canvas: 1);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("read-only", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Canvas_OfARemovedPackage_KeepsItsLastStateAndFrame()
    {
        await using var t = await ALaunchBoardInRosasThread();
        (await PlanThread.Patch(t.W.Rosa, ACard, ifVersion: 1, canvas: 1)).EnsureSuccessStatusCode();
        (await Remove(t.W.Alex)).EnsureSuccessStatusCode();

        var board = await PlanThread.Canvas(t.W.Sam, 1);

        Assert.Equal(("Price page copy", false, true), (board.GetProperty("state").GetProperty("cards")[0].GetProperty("text").GetString(),
            board.GetProperty("can").GetProperty("write").GetBoolean(), board.GetProperty("frame").GetString()!.Contains("/a/canvas/board~0.3.0~")));
    }

    [Fact]
    public async Task Frame_OfAnInstalledPackage_IsItsPageFromTheStoreWithTheSdk()
    {
        await using var t = await ALaunchBoardInRosasThread();
        var url = (await PlanThread.Canvas(t.W.Rosa, 1)).GetProperty("frame").GetString()!;

        var page = await t.W.App.CreateClient().GetStringAsync(url);

        Assert.Contains("data-cowork=\"canvas-sdk\"", page);
        Assert.Contains("<main id=\"board\">", page);
    }
}
