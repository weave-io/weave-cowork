using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The built-in Artifact canvas kind, behind ICanvasKind: its viewers pick how a file shows, it opens with a path in the workspace,
/// and, being built from Artifacts' own events, it has no state and no actions.</summary>
public class ArtifactCanvasTests
{
    static ArtifactCanvas TheArtifactKind() => new();
    static JsonObject OpenedWith(string path) => new() { ["path"] = path };

    [Theory]
    [InlineData("reports/tax-apis/index.html", "html")]
    [InlineData("reports/tax-apis/INDEX.HTM", "html")]
    [InlineData("reviews/tax/review.md", "markdown")]
    [InlineData("charts/cost.png", "image")]
    [InlineData("charts/cost.svg", "svg")]
    [InlineData("data/refunds.csv", "csv")]
    [InlineData("data/refunds.json", "json")]
    [InlineData("contracts/levy.pdf", "pdf")]
    [InlineData("specs/split-payments.docx", "word")]
    public void ViewerFor_AFileItShows_IsTheViewerForItsExtension(string path, string viewer)
    {
        Assert.Equal(viewer, ArtifactCanvas.ViewerFor(path).Id);
    }

    [Theory]
    [InlineData("build/checkout.zip")]
    [InlineData("Makefile")]
    public void ViewerFor_AnyOtherFile_IsTheDownload(string path)
    {
        Assert.Equal("file", ArtifactCanvas.ViewerFor(path).Id);
    }

    [Fact]
    public void ArtifactKind_OfAFile_IsItsViewersId()
    {
        Assert.Equal("csv", ArtifactKinds.Kind("data/refunds.csv"));
    }

    [Fact]
    public void Declaration_IsABuiltInKindWithEveryViewer()
    {
        var d = TheArtifactKind().Declaration;

        Assert.Equal(("artifact", "Artifact", "built-in"), (d.Id, d.Label, d.Drawn));
        Assert.Equal(["html", "markdown", "image", "svg", "csv", "json", "pdf", "word", "file"], d.Viewers.Select(v => v.Id));
    }

    [Fact]
    public void Declaration_HasNoActionsAndNoState()
    {
        var d = TheArtifactKind().Declaration;

        Assert.Empty(d.Actions);
        Assert.Null(d.StateSchema);
    }

    [Fact]
    public void CheckInput_APathInTheWorkspace_IsFine()
    {
        Assert.True(TheArtifactKind().CheckInput(OpenedWith("reports/tax-apis/index.html")).Ok);
    }

    [Theory]
    [InlineData("../secrets.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("")]
    public void CheckInput_APathOutsideTheWorkspace_IsRefused(string path)
    {
        var check = TheArtifactKind().CheckInput(OpenedWith(path));

        Assert.False(check.Ok);
        Assert.Contains("path of a file in the workspace", check.Why);
    }

    [Fact]
    public void CheckInput_NoPath_IsRefused()
    {
        Assert.False(TheArtifactKind().CheckInput(new JsonObject { ["title"] = "Tax APIs compared" }).Ok);
    }

    [Fact]
    public void CheckState_NoState_IsFine()
    {
        Assert.True(TheArtifactKind().CheckState(null).Ok);
    }

    [Fact]
    public void CheckState_AnyState_IsRefused()
    {
        var check = TheArtifactKind().CheckState(new JsonObject { ["steps"] = new JsonArray() });

        Assert.False(check.Ok);
        Assert.Contains("no state", check.Why);
    }

    [Fact]
    public async Task Act_AnyAction_IsRefusedForAnArtifactHasNone()
    {
        var outcome = await TheArtifactKind().Act(new CanvasAct(12, "merge", null, By: 5, OnBehalfOf: 3));

        Assert.False(outcome.Ok);
        Assert.Equal("An artifact has no actions, so it can't merge.", outcome.Text);
    }

    [Theory]
    [InlineData("reports/tax-apis/index.html", "\"Tax APIs compared\", a page (reports/tax-apis/index.html), version 2.")]
    [InlineData("charts/cost.svg", "\"Tax APIs compared\", an image (charts/cost.svg), version 2.")]
    public void Read_AnArtifact_SaysWhatItIsWhereAndWhichVersion(string path, string reading)
    {
        Assert.Equal(reading, TheArtifactKind().Read(new CanvasReading("Tax APIs compared", OpenedWith(path), null, 2)));
    }
}
