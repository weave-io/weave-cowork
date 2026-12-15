using System.Net.Http.Json;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The Notes example (examples/canvas-packages/notes) is a package an admin installs as it is, and its wall's state is shared.</summary>
public class ExampleNotesTests
{
    [Fact]
    public async Task TheNotesExample_InstallsAsItIs()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await Install(w.Alex, ExamplePackages.Zipped("notes"));

        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheNotesExample_OpensAWallWhoseStateIsShared()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher open a wall for the retro");
        (await Install(t.W.Alex, ExamplePackages.Zipped("notes"))).EnsureSuccessStatusCode();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/canvas-packages/notes", new { enabled = true })).EnsureSuccessStatusCode();

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "notes", input = new { name = "Launch retro" } });

        Assert.False(error, text);
        Assert.True((await PlanThread.Canvas(t.W.Rosa, 1)).GetProperty("shared").GetBoolean());
    }
}
