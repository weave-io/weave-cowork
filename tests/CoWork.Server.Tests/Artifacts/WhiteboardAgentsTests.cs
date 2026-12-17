using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// Agents on the whiteboard (whiteboard slice 2): researcher reads Rosa's "Retry flow" as board lines with who is on it and what changed since it
/// last read (cowork_board_read), draws on it as one step of its own (cowork_board_draw), and anyone who sees the thread takes that step back as
/// a whole, or puts it back. A reply from the ask box quotes the parts selected.
/// </summary>
public class WhiteboardAgentsTests
{
    /// <summary>Rosa asks researcher about her sketch (its turn open), in a thread with "Retry flow" on which she drew the fixture's board.</summary>
    sealed record RetryFlowWithResearcher(ResearcherThread T, long Board) : IAsyncDisposable
    {
        public TestApp App => T.W.App;
        public Person Rosa => T.W.Rosa;
        public Person Sam => T.W.Sam;
        public long Researcher => T.W.ResearcherId;
        public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();
        public IReadOnlyList<WhiteboardPart> Parts => WhiteboardLayout.Read(Docs.Open(Board).State);
        public WhiteboardPart Part(string id) => Parts.Single(p => p.Id == id);

        public static async Task<RetryFlowWithResearcher> Drawn()
        {
            var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher what does this flow miss?");
            var opened = await t.W.Rosa.Http.PostAsJsonAsync($"/api/threads/{t.Thread}/whiteboards", new { name = "Retry flow" });
            var board = (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
            var docs = t.W.App.Services.GetRequiredService<SharedDocuments>();
            await docs.Edit(board, new CanvasActor(t.W.Rosa.Id), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", "retry-flow.yjs")), "rosas-browser");
            docs.FlushAll();
            return new(t, board);
        }

        public Task<(string Text, bool Error)> Read(long? board = null) => McpCall.Tool(App, T.Token, WhiteboardTools.ReadTool, new { canvasId = board ?? Board });
        /// <summary>The read as the harness gets it: its content (its text, and a picture when it asked for one).</summary>
        public async Task<JsonArray> ReadAll(object args) =>
            (JsonArray)(await McpCall.Send(App, T.Token, "tools/call", new { name = WhiteboardTools.ReadTool, arguments = args })).Body!["result"]!["content"]!;
        public Task<(string Text, bool Error)> Draw(string steps) => McpCall.Tool(App, T.Token, WhiteboardTools.DrawTool, new { canvasId = Board, steps });
        public Task<HttpResponseMessage> Undo(Person who, string step, string verb = "undo") => who.Http.PostAsync($"/api/canvases/{Board}/whiteboard/steps/{step}/{verb}", null);
        public string LastStep => App.Events("DocumentEdited").Last(e => e.ActorId == Researcher).Data.GetProperty("step").GetProperty("id").GetString()!;

        /// <summary>A person's own change in their browser, as the whiteboard writes it.</summary>
        public async Task Edits(Person who, Action<BoardEdit> change)
        {
            var edit = new BoardEdit(Docs.Open(Board).State);
            change(edit);
            await Docs.Edit(Board, new CanvasActor(who.Id), edit.Write()!.Value.Update, $"{who.Handle}s-browser");
            Docs.FlushAll();
        }

        /// <summary>A person on the board, as their browser reports it: where they look, where they point, what they've selected.</summary>
        public void IsOnTheBoard(Person who, object position) =>
            App.Services.GetRequiredService<CanvasPresence>().Where($"{who.Handle}s-browser", who.Id, T.Thread, T.W.Channel, $"whiteboard:{Board}", JsonSerializer.SerializeToElement(position), null);

        public ValueTask DisposeAsync() => T.DisposeAsync();
    }

    // ---- reading ----

    [Fact]
    public async Task BoardRead_GivesTheBoardAsLines_MarkedAsTheCanvasesContent()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var (text, error) = await w.Read();

        Assert.False(error, text);
        Assert.Contains($"<canvas-content canvas=\"{w.Board}\" kind=\"whiteboard\"", text);
        Assert.Contains("shape b3 box \"Retry in 1 h\" (Rosa) in s1 at 520,190 size 150x62", text);
        Assert.EndsWith(CanvasTools.ContentNote, text);
    }

    [Fact]
    public async Task CanvasRead_OfAWhiteboard_GivesTheBoardAsLines()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var (text, error) = await McpCall.Tool(w.App, w.T.Token, CanvasTools.ReadTool, new { canvasId = w.Board });

        Assert.False(error, text);
        Assert.Contains("shape b3 box \"Retry in 1 h\" (Rosa) in s1 at 520,190 size 150x62", text);
    }

    [Fact]
    public async Task BoardRead_SaysWhoIsOnTheBoard_WhereTheyLook_AndWhatTheyveSelected()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        w.IsOnTheBoard(w.Rosa, new { board = new { x = 100, y = 100, w = 600, h = 300 }, pointer = new[] { 560, 220 }, selected = new[] { "b3" } });

        var (text, _) = await w.Read();

        Assert.Contains("- Rosa: looking at Happy path (s1), with b3 selected, pointing at b3\n", text);
    }

    [Fact]
    public async Task BoardRead_SaysWhatChangedSinceItLastRead_AndByWhom()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Read();
        await w.Edits(w.Sam, b => b.Add("sticky", new() { ["by"] = w.Sam.Id, ["x"] = 900d, ["y"] = 700d, ["w"] = 170d, ["h"] = 130d, ["text"] = "Retries after midnight fail" }));

        var (text, _) = await w.Read();

        Assert.Contains("Changed since you last read it:\n- Sam added n7\n", text);
    }

    [Fact]
    public async Task BoardRead_TheFirstTime_SaysItHasntReadItBefore()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var (text, _) = await w.Read();

        Assert.Contains("You haven't read it before.", text);
    }

    [Fact]
    public async Task BoardRead_OfABoardInAThreadTheAgentMayNotRead_IsRefusedAsIfThereWereNone()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var leads = await w.T.W.Alex.Channel("leads", priv: true);
        var budget = (await w.T.W.Alex.Post(leads, "The Q4 budget")).GetProperty("id").GetInt64();
        await w.T.W.Alex.Post(leads, "Sketching it", budget);
        var opened = await w.T.W.Alex.Http.PostAsJsonAsync($"/api/threads/{budget}/whiteboards", new { name = "Budget" });
        var secret = (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();

        var (text, error) = await w.Read(secret);

        Assert.True(error);
        Assert.Contains($"There's no whiteboard {secret}", text);
    }

    // ---- its picture ----

    [Fact]
    public async Task BoardRead_WithPicture_GivesAPngBesideItsText()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var content = await w.ReadAll(new { canvasId = w.Board, section = "s1", picture = true });

        Assert.Equal(("image", "image/png"), ((string?)content[1]!["type"], (string?)content[1]!["mimeType"]));
    }

    [Fact]
    public async Task BoardRead_WithPicture_SaysWhatThePictureIsOfAndItsSize()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var content = await w.ReadAll(new { canvasId = w.Board, section = "s1", picture = true });

        Assert.Contains("With a picture of section s1 \"Happy path\", 1600×948.\n", (string?)content[0]!["text"]);
    }

    [Fact]
    public async Task BoardRead_WithoutPicture_GivesOnlyItsText()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var content = await w.ReadAll(new { canvasId = w.Board, section = "s1" });

        Assert.Equal(["text"], content.Select(c => (string?)c!["type"]));
    }

    [Fact]
    public async Task BoardRead_WithPicture_IsRecordedAsHavingGivenOne()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        await w.ReadAll(new { canvasId = w.Board, picture = true });

        var called = w.App.Events("CoworkToolCalled").Last(e => e.Data.GetProperty("tool").GetString() == WhiteboardTools.ReadTool);
        Assert.True(called.Data.GetProperty("detail").GetProperty("picture").GetBoolean());
    }

    /// <summary>A picture the researcher showed in <paramref name="thread"/> (an artifact with one version, the picture its file).</summary>
    static async Task<long> APictureShownIn(RetryFlowWithResearcher w, long thread, bool redacted = false)
    {
        using var bitmap = new SKBitmap(8, 6);
        bitmap.Erase(SKColors.SteelBlue);
        var png = SKImage.FromBitmap(bitmap).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        var (sha, size) = await w.App.Services.GetRequiredService<ArtifactStore>().Save(new MemoryStream(png), long.MaxValue);
        using var c = w.App.Sql();
        var channel = c.ExecuteScalar<long>("SELECT channel_id FROM posts WHERE id=@thread", new { thread = w.T.Thread });
        var id = c.ExecuteScalar<long>(@"INSERT INTO artifacts(thread_id, channel_id, agent_id, path, title, kind, version, created_at, updated_at)
            VALUES (@thread, @channel, @agent, 'office-whiteboard.png', 'office-whiteboard.png', 'image', 1, 0, 0) RETURNING id", new { thread, channel, agent = w.Researcher });
        c.Execute(@"INSERT INTO artifact_versions(artifact_id, version, title, kind, entry, size, files, published_by, created_at, redacted)
            VALUES (@id, 1, 'office-whiteboard.png', 'image', 'office-whiteboard.png', @size, 1, @agent, 0, @redacted)", new { id, size, agent = w.Researcher, redacted });
        c.Execute("INSERT INTO artifact_files(artifact_id, version, path, sha256, size, type) VALUES (@id, 1, 'office-whiteboard.png', @sha, @size, 'image/png')", new { id, sha, size });
        return id;
    }

    static WhiteboardPart AnImageOf(long artifact) => new("i1", "image", 2, 900, 660, 320, 240, Text: "office-whiteboard.png", Artifact: artifact, ArtifactVersion: 1);

    [Fact]
    public async Task ImageOf_APictureShownInTheBoardsThread_IsThatPicture()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var artifact = await APictureShownIn(w, w.T.Thread);

        var image = w.App.Services.GetRequiredService<WhiteboardTools>().ImageOf(w.T.Thread, AnImageOf(artifact));

        Assert.Equal("image/png", BoardPicture.Sniff(image!.Bytes));
    }

    [Fact]
    public async Task ImageOf_APictureShownInAnotherThread_IsNone()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var anotherThread = (await w.Rosa.Post(w.T.W.Channel, "Another thread")).GetProperty("id").GetInt64();
        var artifact = await APictureShownIn(w, anotherThread);

        var image = w.App.Services.GetRequiredService<WhiteboardTools>().ImageOf(w.T.Thread, AnImageOf(artifact));

        Assert.Null(image);
    }

    [Fact]
    public async Task ImageOf_ARedactedPicture_IsNone()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var artifact = await APictureShownIn(w, w.T.Thread, redacted: true);

        var image = w.App.Services.GetRequiredService<WhiteboardTools>().ImageOf(w.T.Thread, AnImageOf(artifact));

        Assert.Null(image);
    }

    // ---- drawing ----

    [Fact]
    public async Task BoardDraw_IsOneStep_RecordedAsTheAgentsEdit()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var (text, error) = await w.Draw("group n1 n2 n3 n4 into s2 \"What support hears\"");

        Assert.False(error, text);
        var step = Assert.Single(w.App.Events("DocumentEdited"), e => e.ActorId == w.Researcher);
        Assert.Equal("drawn", step.Data.GetProperty("step").GetProperty("kind").GetString());
        Assert.Equal("s2", w.Part("n4").Section);
    }

    [Fact]
    public async Task BoardDraw_PutsTheAgentOnTheBoard_WhereItDrew()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        await w.Draw("sticky n2 \"Do not honour: never retry\"");

        var here = Assert.Single(w.App.Services.GetRequiredService<CanvasPresence>().In(w.T.Thread), e => e.MemberId == w.Researcher);
        Assert.Equal($"whiteboard:{w.Board}", here.Tab);
        Assert.Equal("[1195,215]", here.Position!.Value.GetProperty("pointer").GetRawText());
    }

    [Fact]
    public async Task BoardDraw_NamingAPartThatIsntThere_IsRefused_AndChangesNothing()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();

        var (text, error) = await w.Draw("move n9 into s1");

        Assert.True(error);
        Assert.Contains("line 1: n9 isn't on the board", text);
        Assert.DoesNotContain(w.App.Events("DocumentEdited"), e => e.ActorId == w.Researcher);
    }

    [Fact]
    public async Task Draw_OnABoardInAnArchivedThread_IsRefused_ItsReadOnly()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.T.Box.End();
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn");
        w.App.Services.GetRequiredService<IEventStore>().Append(ctx => { var batch = new Batch(); Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, w.T.Thread, null, "quiet")); return batch.Events; });

        var refused = await Assert.ThrowsAsync<CanvasRefusedException>(() => w.App.Services.GetRequiredService<WhiteboardAgents>().Draw(w.Board, new CanvasActor(w.Researcher), "sticky n3 \"Changed\""));

        Assert.Contains("read only: its thread is archived", refused.Message);
    }

    // ---- undo and redo ----

    [Fact]
    public async Task UndoAnAgentsChange_TakesTheWholeStepBack()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var before = BoardLines.Print(w.Parts, _ => null);
        await w.Draw("group n1 n2 n3 n4 into s2 \"What support hears\"\nsticky n7 \"Hard declines aren't retried\" in s2");

        (await w.Undo(w.Sam, w.LastStep)).EnsureSuccessStatusCode();

        Assert.Equal(before, BoardLines.Print(w.Parts, _ => null));
    }

    [Fact]
    public async Task UndoAnAgentsChange_IsAnEditByWhoeverTookItBack()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("sticky n3 \"Support can't see which try failed\"");

        (await w.Undo(w.Sam, w.LastStep)).EnsureSuccessStatusCode();

        var undone = w.App.Events("DocumentEdited").Last();
        Assert.Equal((w.Sam.Id, "undone"), (undone.ActorId!.Value, undone.Data.GetProperty("step").GetProperty("kind").GetString()));
    }

    [Fact]
    public async Task UndoAnAgentsChange_KeepsWhatSomeoneChangedSince()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("sticky n3 green \"Support can't see which try failed\"");
        await w.Edits(w.Sam, b => b.Set("n3", "text", "Support sees only the last try"));

        (await w.Undo(w.Rosa, w.LastStep)).EnsureSuccessStatusCode();

        Assert.Equal(("Support sees only the last try", "yellow"), (w.Part("n3").Text, w.Part("n3").Color));
    }

    [Fact]
    public async Task Redo_PutsATakenBackStepBack()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("remove n6");
        (await w.Undo(w.Rosa, w.LastStep)).EnsureSuccessStatusCode();

        (await w.Undo(w.Rosa, w.LastStep, "redo")).EnsureSuccessStatusCode();

        Assert.DoesNotContain(w.Parts, p => p.Id == "n6");
    }

    [Fact]
    public async Task UndoAnAgentsChange_TwiceOver_IsRefused()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("remove n6");
        (await w.Undo(w.Rosa, w.LastStep)).EnsureSuccessStatusCode();

        var again = await w.Undo(w.Sam, w.LastStep);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task UndoAnAgentsChange_BySomeoneWhoDoesntSeeTheThread_IsRefusedAsIfThereWereNone()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("remove n6");
        var outsider = await w.App.Join(w.T.W.Alex, "kim", "Kim");             // not in the checkout app's project

        var r = await w.Undo(outsider, w.LastStep);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task TheBoard_AsTheAppReadsIt_SaysItsAgentsLatestStep()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.Draw("group n1 n2 n3 n4 into s2 \"What support hears\"");

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Board}");

        var step = view.GetProperty("whiteboard").GetProperty("steps")[0];
        Assert.Equal((w.Researcher, "made a section \"What support hears\", moved 4 stickies"), (step.GetProperty("agentId").GetInt64(), step.GetProperty("summary").GetString()));
    }

    // ---- asking about a selection ----

    [Fact]
    public async Task Reply_FromTheAskBox_QuotesTheBoardWithThePartsSelected()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        await w.T.Box.End();
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn");

        (await w.Sam.Http.PostAsJsonAsync($"/api/channels/{w.T.W.Channel}/posts",
            new { body = "@researcher what can you infer?", threadId = w.T.Thread, quote = new { canvasId = w.Board, version = 0, parts = new[] { "n1", "n3", "b3" } } })).EnsureSuccessStatusCode();

        var text = (await w.T.Box.NextDelivery()).Text;
        Assert.Contains($"canvas=\"{w.Board}\" kind=\"whiteboard\" title=\"Retry flow\" parts=\"n1 n3 b3\" about=\"a reply about the whiteboard beside the thread, as it is now, " +
            "about the parts they had selected (n1 n3 b3); read it as board lines with cowork_board_read and draw on it with cowork_board_draw.", text);
    }

    [Fact]
    public async Task Reply_QuotingPartsOfACanvasThatIsntAWhiteboard_IsRefused()
    {
        await using var w = await RetryFlowWithResearcher.Drawn();
        var plan = w.App.Services.GetRequiredService<Canvases>().Open(w.T.Thread, new CanvasActor(w.Rosa.Id), "plan", JsonNode.Parse("{\"name\":\"Q1\"}"), "Q1").CanvasId;

        var r = await w.Sam.Http.PostAsJsonAsync($"/api/channels/{w.T.W.Channel}/posts",
            new { body = "what about these?", threadId = w.T.Thread, quote = new { canvasId = plan, version = 1, parts = new[] { "n1" } } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
