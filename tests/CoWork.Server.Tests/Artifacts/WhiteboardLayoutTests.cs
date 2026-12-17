using System.Text.Json;
using YDotNet.Document;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// The whiteboard's layout read on the server (WhiteboardLayout), against a board the browser wrote: the fixture (Fixtures/whiteboards) is Rosa's
/// "Retry flow" as web/src/whiteboard/layout.ts writes it, with what the web reads back from it (web/scripts/whiteboard-fixtures.mjs), so the
/// server reads every part as the web does.
/// </summary>
public class WhiteboardLayoutTests
{
    static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", name);
    static IReadOnlyList<WhiteboardPart> RetryFlow() => WhiteboardLayout.Read(File.ReadAllBytes(Fixture("retry-flow.yjs")));
    static WhiteboardPart Part(string id) => RetryFlow().Single(p => p.Id == id);

    [Fact]
    public void Read_ABoardTheBrowserWrote_GivesEveryPartTheBrowserReadsBack_InTheSameOrder()
    {
        var web = JsonDocument.Parse(File.ReadAllText(Fixture("retry-flow.json"))).RootElement.EnumerateArray().Select(p => p.GetProperty("id").GetString()!).ToList();

        Assert.Equal(web, RetryFlow().Select(p => p.Id).ToList());
    }

    [Fact]
    public void Read_ABoardTheBrowserWrote_GivesEachPartTheFieldsTheBrowserReadsBack()
    {
        var web = JsonDocument.Parse(File.ReadAllText(Fixture("retry-flow.json"))).RootElement.EnumerateArray().Select(AsWebReadsIt).ToList();

        Assert.Equal(web, RetryFlow().Select(AsServerReadsIt).ToList());
    }

    [Fact]
    public void Read_AShape_GivesItsPlaceSizeTextShapeSectionAndWhoMadeIt()
    {
        Assert.Equal(new WhiteboardPart("b2", "shape", 2, 300, 166, 150, 110, Text: "Declined?", Shape: "diamond", Section: "s1"), Part("b2"));
    }

    [Fact]
    public void Read_ASticky_GivesItsColour()
    {
        Assert.Equal(("Bank says \"do not honour\": retrying won't help", "pink", 3L), (Part("n2").Text, Part("n2").Color, Part("n2").By));
    }

    [Fact]
    public void Read_AnArrow_GivesThePartsItsEndsFollow()
    {
        Assert.Equal(("b3", "b5", "after 3 tries"), (Part("a4").From, Part("a4").To, Part("a4").Text));
    }

    [Fact]
    public void Read_AnArrowWithAFreeEnd_GivesWhereThatEndIs()
    {
        Assert.Equal(("n4", null, (1400d, 600d)), (Part("a5").From, Part("a5").To, Part("a5").ToAt));
    }

    [Fact]
    public void Read_APenStroke_GivesItsPointsFromItsCorner()
    {
        Assert.Equal([(5d, 60d), (60d, 8.5d), (170d, 4d), (226d, 58d), (168d, 115.2d), (55d, 112d), (5d, 60d)], Part("k1").Points!);
    }

    [Fact]
    public void Read_AnImage_GivesTheArtifactAndVersionItShows_NeverThePicture()
    {
        Assert.Equal(new WhiteboardPart("i1", "image", 2, 900, 660, 320, 240, Text: "office-whiteboard.jpg", Artifact: 7, ArtifactVersion: 1), Part("i1"));
    }

    [Fact]
    public void Read_ADeletedSticky_IsntOnTheBoard()
    {
        Assert.DoesNotContain(RetryFlow(), p => p.Id == "n5");
    }

    [Fact]
    public void Read_AnArrowWhosePartIsGone_IsLeftOut()
    {
        var board = WithPartDeleted("b5");

        Assert.DoesNotContain(WhiteboardLayout.Read(board), p => p.Id == "a4");
    }

    [Fact]
    public void Read_APartInASectionThatIsGone_IsInNoSection()
    {
        var board = WithPartDeleted("s1");

        Assert.Null(WhiteboardLayout.Read(board).Single(p => p.Id == "b1").Section);
    }

    [Fact]
    public void Read_AnEmptyBoard_GivesNoParts()
    {
        Assert.Empty(WhiteboardLayout.Read([]));
    }

    [Theory]
    [InlineData("n3", 3)]
    [InlineData("s12", 12)]
    [InlineData("n03", 0)]
    [InlineData("3", 0)]
    [InlineData("Nx", 0)]
    public void NumberOf_ABoardId_IsTheNumberAfterItsLetter(string id, int number)
    {
        Assert.Equal(number, WhiteboardLayout.NumberOf(id));
    }

    static byte[] WithPartDeleted(string id)
    {
        using var doc = new Doc();
        var parts = doc.Map(WhiteboardLayout.PartsName);
        using (var tx = doc.WriteTransaction()) tx.ApplyV1(File.ReadAllBytes(Fixture("retry-flow.yjs")));
        using (var tx = doc.WriteTransaction()) parts.Remove(tx, id);
        using var read = doc.ReadTransaction();
        return read.StateDiffV1(null!);
    }

    // one part as a line of its fields, as each side reads it (the web leaves out what a kind doesn't have; the server has it as null)
    static string AsWebReadsIt(JsonElement p)
    {
        string? S(string k) => p.TryGetProperty(k, out var v) ? v.GetString() : null;
        double? N(string k) => p.TryGetProperty(k, out var v) ? v.GetDouble() : null;
        var points = p.TryGetProperty("points", out var pts) ? string.Join(' ', pts.EnumerateArray().Select(xy => FormattableString.Invariant($"{xy[0].GetDouble()},{xy[1].GetDouble()}"))) : null;
        return Line(S("id"), S("kind"), N("by"), N("x"), N("y"), N("w"), N("h"), S("text"), S("color"), S("shape"), S("section"), S("from"), S("to"),
            N("fromX"), N("fromY"), N("toX"), N("toY"), points, N("artifact"), N("version"));
    }

    static string AsServerReadsIt(WhiteboardPart p) =>
        Line(p.Id, p.Kind, p.By, p.X, p.Y, p.W, p.H, p.Text, p.Color, p.Shape, p.Section, p.From, p.To, p.FromAt?.X, p.FromAt?.Y, p.ToAt?.X, p.ToAt?.Y,
            p.Points is null ? null : string.Join(' ', p.Points.Select(xy => FormattableString.Invariant($"{xy.X},{xy.Y}"))), (double?)p.Artifact, (double?)p.ArtifactVersion);

    static string Line(params object?[] fields) => string.Join(" | ", fields.Select(f => f switch
    {
        null => "-", double d => d.ToString(System.Globalization.CultureInfo.InvariantCulture), long l => l.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => f.ToString(),
    }));
}
