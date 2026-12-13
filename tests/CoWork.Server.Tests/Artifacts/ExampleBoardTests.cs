using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The Board example (examples/canvas-packages/board) is a package an admin installs as it is, and its board opens with three empty columns.</summary>
public class ExampleBoardTests
{
    [Fact]
    public async Task TheBoardExample_InstallsAsItIs()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await Install(w.Alex, ExamplePackages.Zipped("board"));

        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheBoardExample_OpensWithToDoDoingAndDone()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a board for the launch");
        var w = t.W;
        (await Install(w.Alex, ExamplePackages.Zipped("board"))).EnsureSuccessStatusCode();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/canvas-packages/board", new { enabled = true })).EnsureSuccessStatusCode();

        var (text, error) = await McpCall.Tool(w.App, t.Token, "cowork_canvas_open", new { kind = "board", input = new { name = "Launch board" } });

        Assert.False(error, text);
        var board = await PlanThread.Canvas(w.Rosa, 1);
        Assert.Equal(["To do", "Doing", "Done"], board.GetProperty("state").GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
    }
}
