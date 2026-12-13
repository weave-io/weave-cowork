using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Viewers from canvas packages: Diagram, which ships with CoWork, declares fileTypes [".mmd"], so a .mmd file an agent shows is drawn
/// by Diagram's page wherever Diagram is on. The artifact names its viewer with the page's signed address; anything else keeps CoWork's own.</summary>
public class PackageViewerTests
{
    const string Flow = "flowchart TD\n  cart[Cart] --> pay(Payment)\n";

    /// <summary>researcher shows a file at <paramref name="path"/> in Rosa's thread in Checkout app. Returns its artifact as Rosa reads it.</summary>
    static async Task<JsonElement> Shown(ResearcherThread t, string path, string text)
    {
        var call = McpCall.Tool(t.W.App, t.Token, "cowork_show", new { path });
        var ask = await NextCollect(t.Box.Collects);
        (await Upload(t.W.App, t.Token, t.Thread, ask.RequestId, path, Path.GetFileName(path), (Path.GetFileName(path), Utf8(text)))).EnsureSuccessStatusCode();
        var (said, error) = await call;
        Assert.False(error, said);
        return await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");
    }

    static Task<ResearcherThread> RosasThread() => ResearcherThread.StartedBy(w => w.Rosa, "@researcher draw the checkout flow");

    [Fact]
    public async Task AMmdFile_IsDrawnByDiagram()
    {
        await using var t = await RosasThread();

        var artifact = await Shown(t, "docs/checkout-flow.mmd", Flow);

        Assert.Equal("diagram", artifact.GetProperty("viewer").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task AMmdFile_NamesDiagramsPageAtASignedAddress()
    {
        await using var t = await RosasThread();

        var artifact = await Shown(t, "docs/checkout-flow.mmd", Flow);

        Assert.Matches(@"^/a/canvas/diagram~1\.0\.0~\d+~[\w-]{32}/index\.html$", artifact.GetProperty("viewer").GetProperty("frame").GetString());
    }

    [Fact]
    public async Task AMmdFile_InAProjectWhoseLeadTurnedDiagramOff_HasCoWorksOwnViewer()
    {
        await using var t = await RosasThread();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/canvas-packages/diagram", new { enabled = false })).EnsureSuccessStatusCode();

        var artifact = await Shown(t, "docs/checkout-flow.mmd", Flow);

        Assert.Equal(JsonValueKind.Null, artifact.GetProperty("viewer").ValueKind);
    }

    [Fact]
    public async Task AMarkdownFile_HasCoWorksOwnViewer()
    {
        await using var t = await RosasThread();

        var artifact = await Shown(t, "docs/review.md", "# Review");

        Assert.Equal(JsonValueKind.Null, artifact.GetProperty("viewer").ValueKind);
    }

    [Fact]
    public async Task DiagramsPage_ServesTheFlowchartRendererBesideIt()
    {
        await using var t = await RosasThread();
        var frame = (await Shown(t, "docs/checkout-flow.mmd", Flow)).GetProperty("viewer").GetProperty("frame").GetString()!;

        var script = await t.W.App.CreateClient().GetAsync(frame.Replace("index.html", "flowchart.js"));

        Assert.True(script.IsSuccessStatusCode);
    }
}
