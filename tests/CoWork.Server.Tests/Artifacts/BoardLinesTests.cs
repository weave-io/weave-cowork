namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// Board lines (whiteboard slice 2, decision 11): the one text form of a whiteboard, which agents read and write back. Printed and parsed in one
/// place, tested both ways: printing a board and parsing it gives the same board; parsing printed lines and printing them gives the same lines.
/// The board is the fixture the browser wrote (Rosa's "Retry flow").
/// </summary>
public class BoardLinesTests
{
    static readonly Dictionary<long, string> People = new() { [2] = "Rosa", [3] = "Sam" };
    static string? NameOf(long id) => People.GetValueOrDefault(id);
    static long IdOf(string name) => People.FirstOrDefault(kv => kv.Value == name).Key;
    static IReadOnlyList<WhiteboardPart> RetryFlow() =>
        WhiteboardLayout.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", "retry-flow.yjs")));

    /// <summary>A part as lines carry it: a drawing's ink stays the board's.</summary>
    /// <summary>A part as its line carries it: a drawing without its ink, an image without its artifact's version.</summary>
    static WhiteboardPart AsLinesCarryIt(WhiteboardPart p) => p.Kind == "stroke" ? p with { Points = null } : p.Kind == "image" ? p with { ArtifactVersion = null } : p;

    const string RetryFlowLines = """
        section s1 "Happy path" (Rosa) at 50,60 size 790x400
        drawing k1 (Rosa) in s1 at 480,162 size 230x120 circles b3
        shape b1 box "Charge card" (Rosa) in s1 at 90,190 size 150x62
        shape b2 diamond "Declined?" (Rosa) in s1 at 300,166 size 150x110
        shape b3 box "Retry in 1 h" (Rosa) in s1 at 520,190 size 150x62
        shape b4 pill "Order paid" (Rosa) in s1 at 300,360 size 150x52
        shape b5 box "Email customer" (Rosa) in s1 at 650,360 size 160x56
        text t1 "3 tries? or 24 h?" (Rosa) in s1 at 560,110 size 160x24
        image i1 "office-whiteboard.jpg" (Rosa) at 900,660 size 320x240 artifact 7
        shape b6 ellipse "Fraud check" (Rosa) at 120,520 size 140x80
        sticky n1 yellow "Customers get 3 emails for one decline" (Sam) at 900,90 size 170x130
        sticky n2 pink "Bank says \"do not honour\": retrying won't help" (Sam) at 1110,150 size 170x130
        sticky n3 yellow "Support can't see which retry failed" (Sam) at 950,300 size 170x130
        sticky n4 green "They update the card and we retry the old one" (Sam) at 1180,330 size 170x130
        sticky n6 lilac "Ask the bank about retry windows" (Sam) at 1120,500 size 170x130
        arrow a1 b1 → b2 (Rosa)
        arrow a2 b2 → b3 "yes" (Rosa)
        arrow a3 b2 → b4 "no" (Rosa)
        arrow a4 b3 → b5 "after 3 tries" (Rosa)
        arrow a5 n4 → 1400,600 (Sam)

        """;

    static string Lines(string s) => s.Replace("\r", "");

    [Fact]
    public void Print_ABoard_GivesALinePerPart_SectionsAndWhatTheyHoldFirst_ArrowsLast()
    {
        Assert.Equal(Lines(RetryFlowLines), BoardLines.Print(RetryFlow(), NameOf));
    }

    [Fact]
    public void PrintThenParse_GivesTheSameBoard()
    {
        var board = RetryFlow();

        var (lines, errors) = BoardLines.Parse(BoardLines.Print(board, NameOf));

        Assert.Empty(errors);
        Assert.Equal(board.Select(AsLinesCarryIt).OrderBy(p => p.Id), lines.Select(l => BoardLines.ToPart(l, IdOf)).OrderBy(p => p.Id));
    }

    [Fact]
    public void ParseThenPrint_GivesTheSameLines()
    {
        var (lines, _) = BoardLines.Parse(RetryFlowLines);

        var parts = lines.Select(l => BoardLines.ToPart(l, IdOf)).ToList();
        var reprinted = string.Concat(lines.Select(l => BoardLines.Print(l) + "\n"));

        Assert.Equal(Lines(RetryFlowLines).TrimEnd('\n') + "\n", reprinted);
        Assert.Equal(20, parts.Count);
    }

    [Fact]
    public void Print_TextWithQuotesAndLines_EscapesThem_AndParseGivesThemBack()
    {
        var sticky = new BoardLine("sticky", "n7", "yellow", "Two lines\nwith \"quotes\" and a \\", "Sam");

        var (lines, _) = BoardLines.Parse(BoardLines.Print(sticky));

        Assert.Equal(sticky.Text, Assert.Single(lines).Text);
    }

    [Fact]
    public void Parse_ALineSaysOnlyWhatItSays_TheRestIsLeftUnsaid()
    {
        var line = BoardLines.ParseLine("sticky n3 \"Card declined twice\" in s2", out _)!;

        Assert.Equal(("Card declined twice", "s2", null, null, null), (line.Text, line.Section, line.Style, line.At, line.Size));
    }

    [Fact]
    public void Parse_AnImageLine_SaysItsNameAndTheArtifactItShows()
    {
        var line = BoardLines.ParseLine("image i2 \"office-whiteboard.jpg\" (Rosa) in s1 at 40,500 size 320x240 artifact 12", out _)!;

        Assert.Equal(("image", "office-whiteboard.jpg", "s1", 12L), (line.Kind, line.Text, line.Section, line.Artifact));
    }

    [Fact]
    public void Parse_AnArtifactOnAPartThatIsntAnImage_SaysOnlyAnImageShowsOne()
    {
        BoardLines.ParseLine("sticky n3 \"Card declined\" artifact 12", out var why);

        Assert.Equal("only an image shows an artifact.", why);
    }

    [Fact]
    public void Parse_ClausesInAnyOrder_AndAnArrowWrittenWithAHyphen()
    {
        var line = BoardLines.ParseLine("arrow a9 n5 -> d1 \"split here\"", out _)!;

        Assert.Equal(("n5", "d1", "split here"), (line.From!.Id, line.To!.Id, line.Text));
    }

    [Fact]
    public void Parse_APartBesideAnother_SaysWhichAndWhere()
    {
        var line = BoardLines.ParseLine("sticky n7 \"Hard declines aren't retried\" right of s1", out _)!;

        Assert.Equal(new BoardBeside("right of", "s1"), line.Beside);
    }

    [Theory]
    [InlineData("note n3 \"hi\"", "isn't a part of a board")]
    [InlineData("sticky \"hi\"", "needs its id")]
    [InlineData("sticky b3 \"hi\"", "isn't a sticky's id")]
    [InlineData("sticky n3 \"hi", "quote isn't closed")]
    [InlineData("sticky n3 orange \"hi\"", "isn't a sticky's colour")]
    [InlineData("shape b3 hexagon", "isn't a shape")]
    [InlineData("sticky n3 at here", "\"at\" says where")]
    [InlineData("arrow a3 b1 b2", "an arrow says its ends")]
    [InlineData("sticky n3 \"hi\" please", "isn't something a line says")]
    public void Parse_ALineThatDoesntParse_IsRefusedWithWhy(string line, string why)
    {
        var (_, errors) = BoardLines.Parse("section s1 \"Fine\"\n" + line);

        Assert.Contains(why, Assert.Single(errors).ToString());
        Assert.Equal(2, errors[0].Line);
    }
}
