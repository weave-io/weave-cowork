namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// Draw (whiteboard slice 2): an agent's change to a board as board lines, applied as one step on Rosa's "Retry flow" (the fixture the browser
/// wrote), keeping the layout's rules as the browser does: ids by the board's counter, sections that hold what's in them, arrows that go with
/// their parts. A line that doesn't work refuses the whole step.
/// </summary>
public class BoardDrawTests
{
    const long Researcher = 7;
    static byte[] RetryFlow() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", "retry-flow.yjs"));

    static (BoardEdit Board, DrawOutcome Outcome) Draw(string steps)
    {
        var board = new BoardEdit(RetryFlow());
        return (board, BoardDraw.Apply(board, steps, Researcher));
    }

    /// <summary>The board as everyone reads it once the step's update is merged.</summary>
    static IReadOnlyList<WhiteboardPart> Merged(BoardEdit board) => WhiteboardLayout.Read(SharedDocuments.Merge(RetryFlow(), [board.Write()!.Value.Update]));
    static WhiteboardPart Part(IReadOnlyList<WhiteboardPart> board, string id) => board.Single(p => p.Id == id);

    [Fact]
    public void Group_StickiesIntoANewSection_PutsThemInIt_InsideItsArea()
    {
        var (board, outcome) = Draw("group n1 n2 n3 n4 into s2 \"What support hears\"");

        var after = Merged(board);
        var section = BoardGeometry.Rect(Part(after, "s2"));
        Assert.Empty(outcome.Errors);
        Assert.All(new[] { "n1", "n2", "n3", "n4" }, id =>
        {
            Assert.Equal("s2", Part(after, id).Section);
            Assert.True(section.Contains(BoardGeometry.Rect(Part(after, id)).Centre));
        });
    }

    [Fact]
    public void Group_StickiesIntoANewSection_SaysWhatItDid()
    {
        var (_, outcome) = Draw("group n1 n2 n3 n4 into s2 \"What support hears\"");

        Assert.Equal("made a section \"What support hears\", moved 4 stickies", outcome.Summary);
    }

    [Fact]
    public void Summary_OfAStickyThatOnlyWentIntoASection_SaysItMoved()
    {
        var changes = new[] { new PartChange("n1", new() { ["section"] = "" }, new() { ["section"] = "s2" }) };

        var summary = BoardDraw.Summary(changes, _ => "sticky");

        Assert.Equal("moved a sticky", summary);
    }

    [Fact]
    public void ALineForAPartOnTheBoard_ChangesWhatItSays_AndLeavesTheRest()
    {
        var (board, _) = Draw("sticky n3 \"Support can't see which try failed\"");

        var change = Assert.Single(board.Changes());
        Assert.Equal(("n3", "text"), (change.Id, Assert.Single(change.After!.Keys)));
    }

    [Fact]
    public void ALineWithANewId_AddsThePart_ByTheAgent_WithTheNextId()
    {
        var (board, outcome) = Draw("sticky n7 pink \"Hard declines aren't retried\" right of s1");

        var added = Part(Merged(board), "n7");
        Assert.Empty(outcome.Errors);
        Assert.Equal(("sticky", "pink", Researcher), (added.Kind, added.Color, added.By));
    }

    [Fact]
    public void ALineWithAnIdTheBoardGaveBefore_IsRefused_SayingWhichIdANewPartTakes()
    {
        var (board, outcome) = Draw("sticky n5 \"Again\"");

        Assert.Contains("a new sticky takes n7", Assert.Single(outcome.Errors).Why);
        Assert.Empty(board.Changes());
    }

    [Fact]
    public void AStepNamingAPartThatIsntThere_IsRefusedAsAWhole()
    {
        var (_, outcome) = Draw("sticky n3 \"Changed\"\nmove n9 into s1");

        var error = Assert.Single(outcome.Errors);
        Assert.Equal((2, true), (error.Line, error.Why.Contains("n9 isn't on the board")));
    }

    [Fact]
    public void Move_ASection_MovesWhatItHolds()
    {
        var (board, _) = Draw("move s1 by 100,0");

        var after = Merged(board);
        Assert.Equal((150d, 190d), (Part(after, "s1").X, Part(after, "b1").X));
    }

    [Fact]
    public void Move_APartOutOfItsSection_PutsItInNone()
    {
        var (board, _) = Draw("move b5 to 900,700");

        Assert.Null(Part(Merged(board), "b5").Section);
    }

    [Fact]
    public void Remove_APart_RemovesTheArrowsThatFollowIt()
    {
        var (board, _) = Draw("remove b3");

        var ids = Merged(board).Select(p => p.Id).ToList();
        Assert.DoesNotContain("a2", ids);
        Assert.DoesNotContain("a4", ids);
    }

    [Fact]
    public void Move_AnImage_KeepsTheArtifactItShows()
    {
        var (board, _) = Draw("move i1 to 60,700");

        var image = Part(Merged(board), "i1");
        Assert.Equal((60d, 700d, 7L, 1), (image.X, image.Y, image.Artifact, image.ArtifactVersion));
    }

    [Fact]
    public void ANewImage_IsRefused_ImagesComeFromPeopleDroppingThem()
    {
        var (_, outcome) = Draw("image i2 \"chart.png\" at 40,40 size 200x100 artifact 9");

        Assert.Contains("drops or pastes", Assert.Single(outcome.Errors).Why);
    }

    [Fact]
    public void Connect_TwoParts_AddsAnArrowBetweenThem()
    {
        var (board, _) = Draw("connect n2 → b2 \"hard decline\"");

        var arrow = Part(Merged(board), "a6");
        Assert.Equal(("n2", "b2", "hard decline"), (arrow.From, arrow.To, arrow.Text));
    }

    [Fact]
    public void ANewArrowAndTheStickyItFollows_InOneStep_FollowEachOther()
    {
        var (board, outcome) = Draw("sticky n7 \"Split hard declines\" below s1\narrow a6 n7 → b2 \"split here\"");

        Assert.Empty(outcome.Errors);
        Assert.Equal("n7", Part(Merged(board), "a6").From);
    }

    [Fact]
    public void LayOut_PartsInARow_PutsThemSideBySide()
    {
        var (board, _) = Draw("lay out n1 n2 n3 in a row");

        var after = Merged(board);
        Assert.Equal((Part(after, "n1").Y, Part(after, "n1").Y), (Part(after, "n2").Y, Part(after, "n3").Y));
    }

    [Fact]
    public void ADrawing_CirclingAPart_ReadsBackAsCirclingIt()
    {
        var (board, _) = Draw("drawing k2 circles b6");

        var after = Merged(board);
        Assert.Equal(["b6"], BoardGeometry.Marks(Part(after, "k2"), after).Circles);
    }

    [Fact]
    public void Write_IsOneUpdate_FromAClientThatHasntWrittenOnTheBoard()
    {
        var (board, _) = Draw("sticky n3 \"Changed\"\nremove n6");

        var (update, client) = board.Write()!.Value;

        Assert.DoesNotContain(client, YjsStateVector.ClientsOf(RetryFlow()));
        Assert.Contains(client, YjsStateVector.ClientsOf(SharedDocuments.Merge(RetryFlow(), [update])));
    }
}
