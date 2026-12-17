using System.Xml.Linq;
using SkiaSharp;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// A picture of a whiteboard drawn by the server for agents (whiteboard slice 3, cowork_board_read's picture): one section of Rosa's "Retry flow"
/// (the fixture the browser wrote), or the whole board, as a standalone SVG with each part's id beside it, and that SVG as a PNG drawn with no
/// browser.
/// </summary>
public class BoardPictureTests
{
    static readonly Dictionary<long, string> People = new() { [2] = "Rosa", [3] = "Sam" };
    static string? NameOf(long id) => People.GetValueOrDefault(id);
    static IReadOnlyList<WhiteboardPart> RetryFlow() =>
        WhiteboardLayout.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", "retry-flow.yjs")));
    static BoardImage? NoPictures(WhiteboardPart _) => null;

    static XDocument Parsed(string svg) => XDocument.Parse(svg);
    static readonly XNamespace S = "http://www.w3.org/2000/svg";
    /// <summary>The ids the picture tags its parts with.</summary>
    static HashSet<string> IdsIn(string svg) => Parsed(svg).Descendants(S + "text").Where(t => (string?)t.Attribute("class") == "id").Select(t => t.Value).ToHashSet();

    /// <summary>A sticky of Sam's saying <paramref name="text"/>, alone on a board.</summary>
    static IReadOnlyList<WhiteboardPart> AStickySaying(string text) => [new("n1", "sticky", 3, 100, 100, 170, 130, Text: text, Color: "yellow")];

    /// <summary>Rosa's photo of the office whiteboard (artifact 7), alone on a board.</summary>
    static IReadOnlyList<WhiteboardPart> APhoto() => [new("i1", "image", 2, 0, 0, 320, 240, Text: "office-whiteboard.jpg", Artifact: 7, ArtifactVersion: 1)];

    static byte[] APng(int w = 8, int h = 6)
    {
        using var bitmap = new SKBitmap(w, h);
        bitmap.Erase(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    static (int W, int H) SizeOf(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        return (bitmap.Width, bitmap.Height);
    }

    /// <summary>A plain SVG of this size, to rasterise.</summary>
    static string AnSvgOf(int w, int h) => $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{w}\" height=\"{h}\" viewBox=\"0 0 {w} {h}\"><rect width=\"{w}\" height=\"{h}\" fill=\"#fde68a\"/></svg>";

    // ---- what it shows ----

    [Fact]
    public void Svg_OfASection_ShowsOnlyTheSectionWhatItHoldsAndTheArrowsToOrFromThem()
    {
        var svg = BoardPicture.Svg(RetryFlow(), "s1", NameOf, NoPictures);

        Assert.Equal(["a1", "a2", "a3", "a4", "b1", "b2", "b3", "b4", "b5", "k1", "s1", "t1"], IdsIn(svg).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Svg_OfTheWholeBoard_ShowsEveryPart()
    {
        var board = RetryFlow();

        var svg = BoardPicture.Svg(board, null, NameOf, NoPictures);

        Assert.Equal(board.Select(p => p.Id).Order(StringComparer.Ordinal), IdsIn(svg).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Svg_OfASection_FitsTheSectionWithItsNameAboveAndAMargin()
    {
        var svg = BoardPicture.Svg(RetryFlow(), "s1", NameOf, NoPictures);

        Assert.Equal("18 -14 854 506", (string?)Parsed(svg).Root!.Attribute("viewBox"));
    }

    [Fact]
    public void Svg_IsStandalone_WithNoCssVariablesForeignObjectsOrOutsideReferences()
    {
        var svg = BoardPicture.Svg(RetryFlow(), null, NameOf, _ => new BoardImage(APng(), "image/png"));

        var hrefs = Parsed(svg).Descendants().Attributes().Where(a => a.Name.LocalName == "href").Select(a => a.Value);
        Assert.DoesNotContain("var(--", svg);
        Assert.DoesNotContain("foreignObject", svg);
        Assert.All(hrefs, h => Assert.StartsWith("data:image/", h));
    }

    [Fact]
    public void Svg_DrawsADrawingInItsMakersColour()
    {
        var svg = BoardPicture.Svg(RetryFlow(), "s1", NameOf, NoPictures);

        // k1 is Rosa's (member 2): the web's avatarColor(2)
        Assert.Contains("stroke=\"#C2410C\"", svg);
    }

    [Fact]
    public void Svg_OfAStickyWithAngleBracketsAmpersandsAndQuotes_IsWellFormedAndKeepsItsWords()
    {
        var svg = BoardPicture.Svg(AStickySaying("a < b & \"c\" 'd'"), null, NameOf, NoPictures);

        var texts = Parsed(svg).Descendants(S + "text").Select(t => t.Value);
        Assert.Contains("a < b & \"c\" 'd'", texts);
    }

    [Fact]
    public void Svg_OfAStickyWithTextLongerThanItHolds_CutsItWithAnEllipsis()
    {
        var svg = BoardPicture.Svg(AStickySaying(string.Join(' ', Enumerable.Repeat("Customers get three emails for one decline.", 12))), null, NameOf, NoPictures);

        var lines = Parsed(svg).Descendants(S + "text").Where(t => (string?)t.Attribute("font-size") == "13.5").Select(t => t.Value).ToList();
        Assert.Equal(5, lines.Count);
        Assert.EndsWith("…", lines[^1]);
    }

    [Fact]
    public void Svg_OfAStickyWithShortText_KeepsItOnOneLine()
    {
        var svg = BoardPicture.Svg(AStickySaying("Retry later"), null, NameOf, NoPictures);

        var lines = Parsed(svg).Descendants(S + "text").Where(t => (string?)t.Attribute("font-size") == "13.5").Select(t => t.Value);
        Assert.Equal(["Retry later"], lines);
    }

    // ---- images ----

    [Fact]
    public void Svg_OfAnImageWithItsPicture_EmbedsThePictureAsADataUri()
    {
        var svg = BoardPicture.Svg(APhoto(), null, NameOf, _ => new BoardImage(APng(), "image/png"));

        var image = Parsed(svg).Descendants(S + "image").Single();
        Assert.StartsWith("data:image/png;base64,", (string?)image.Attribute("href"));
    }

    [Fact]
    public void Svg_OfAnImageWithoutItsPicture_DrawsAPlaceholderWithItsName()
    {
        var svg = BoardPicture.Svg(APhoto(), null, NameOf, NoPictures);

        var doc = Parsed(svg);
        Assert.Empty(doc.Descendants(S + "image"));
        Assert.Contains("office-whiteboard.jpg", doc.Descendants(S + "text").Select(t => t.Value));
    }

    [Fact]
    public void Svg_OfAnImageWhoseBytesArentAPicture_DrawsThePlaceholder()
    {
        var svg = BoardPicture.Svg(APhoto(), null, NameOf, _ => new BoardImage("<html>not a picture</html>"u8.ToArray(), "image/png"));

        Assert.Empty(Parsed(svg).Descendants(S + "image"));
    }

    // ---- the PNG ----

    [Fact]
    public void Png_IsAPngOfTheSvgsSize_ScaledToTheLongestSideAllowed()
    {
        var png = BoardPicture.Png(AnSvgOf(854, 506), maxSide: 1600);

        Assert.Equal((1600, 948), SizeOf(png.Bytes));
        Assert.Equal((1600, 948), (png.Width, png.Height));
    }

    [Fact]
    public void Png_OfABoardBiggerThanTheLongestSide_IsScaledDownToIt()
    {
        var png = BoardPicture.Png(AnSvgOf(3200, 1000), maxSide: 1600);

        Assert.Equal((1600, 500), SizeOf(png.Bytes));
    }

    [Fact]
    public void Png_OfASmallBoard_IsAtMostTwiceItsSize()
    {
        var png = BoardPicture.Png(AnSvgOf(300, 200), maxSide: 1600);

        Assert.Equal((600, 400), SizeOf(png.Bytes));
    }

    [Fact]
    public void Png_OfTheWholeBoard_DrawsWithNoBrowser()
    {
        var svg = BoardPicture.Svg(RetryFlow(), null, NameOf, _ => new BoardImage(APng(64, 48), "image/png"));

        var png = BoardPicture.Png(svg);

        Assert.Equal("image/png", BoardPicture.Sniff(png.Bytes));
    }
}
