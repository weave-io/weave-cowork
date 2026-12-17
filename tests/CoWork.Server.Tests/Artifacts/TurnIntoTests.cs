using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// Turn into a Diagram or a Plan (whiteboard slice 4, decision 6): Rosa selects Happy path on "Retry flow" and picks Turn into a Diagram, which gives
/// the work to researcher as her mention, quoting the parts; researcher opens a Diagram from them, which links back to the section, and the board
/// says what its parts turned into. Nothing turns into anything in an archived thread.
/// </summary>
public class TurnIntoTests
{
    /// <summary>Rosa's thread with researcher (its turn open) and "Retry flow" drawn as the fixture's board: Happy path is s1.</summary>
    sealed record RetryFlow(ResearcherThread T, long Board) : IAsyncDisposable
    {
        public TestApp App => T.W.App;
        public Person Rosa => T.W.Rosa;
        public Person Sam => T.W.Sam;

        public static async Task<RetryFlow> Drawn()
        {
            var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher what does this flow miss?");
            var opened = await t.W.Rosa.Http.PostAsJsonAsync($"/api/threads/{t.Thread}/whiteboards", new { name = "Retry flow" });
            var board = (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
            var docs = t.W.App.Services.GetRequiredService<SharedDocuments>();
            await docs.Edit(board, new CanvasActor(t.W.Rosa.Id), File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "whiteboards", "retry-flow.yjs")), "rosas-browser");
            docs.FlushAll();
            return new(t, board);
        }

        /// <summary>researcher's turn ends, so the next post reaches it as a delivery of its own.</summary>
        public async Task ResearcherIsIdle()
        {
            await T.Box.End();
            await Wait.Until(() => App.Events("TurnEnded").Count == 1, "the turn");
        }

        /// <summary>Turn into, as the board's menu sends it: the person's reply mentioning the agent, quoting the parts, with what to make.</summary>
        public Task<HttpResponseMessage> TurnInto(Person who, string into, params string[] parts) =>
            who.Http.PostAsJsonAsync($"/api/channels/{T.W.Channel}/posts", new
            {
                body = $"@researcher turn Happy path into a {into}", threadId = T.Thread,
                quote = new { canvasId = Board, version = 0, parts, turnInto = into },
            });

        /// <summary>researcher opens a Diagram, in its turn, made from these parts of a board.</summary>
        public async Task<(string Text, bool Error, long? Diagram)> OpensADiagramFrom(long board, params string[] parts)
        {
            var (text, error) = await McpCall.Tool(App, T.Token, CanvasTools.OpenTool, new
            {
                kind = "diagram", input = new { name = "Retry flow" }, state = new { source = "flowchart LR\n  charge[Charge card] --> declined{Declined?}" },
                from = new { canvasId = board, parts },
            });
            var diagram = error ? (long?)null : App.Events("CanvasOpened").Last().Data.GetProperty("canvasId").GetInt64();
            return (text, error, diagram);
        }

        public Task<JsonElement> Canvas(Person who, long id) => who.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{id}");

        public ValueTask DisposeAsync() => T.DisposeAsync();
    }

    // ---- Turn into gives the work ----

    [Fact]
    public async Task TurnInto_GivesTheWorkAsAMentionFromWhoeverPickedIt_QuotingTheParts()
    {
        await using var w = await RetryFlow.Drawn();
        await w.ResearcherIsIdle();

        (await w.TurnInto(w.Rosa, "diagram", "s1")).EnsureSuccessStatusCode();

        var text = (await w.T.Box.NextDelivery()).Text;
        Assert.Contains($"<cowork-message from=\"@rosa\"", text);
        Assert.Contains($"canvas=\"{w.Board}\" kind=\"whiteboard\" title=\"Retry flow\" parts=\"s1\" turn-into=\"diagram\"", text);
    }

    [Fact]
    public async Task TurnInto_TellsTheAgentToReadThePartsAndOpenTheCanvasFromThem()
    {
        await using var w = await RetryFlow.Drawn();
        await w.ResearcherIsIdle();

        (await w.TurnInto(w.Rosa, "plan", "s1")).EnsureSuccessStatusCode();

        var text = (await w.T.Box.NextDelivery()).Text;
        Assert.Contains($"read them with cowork_board_read {{ canvasId: {w.Board}, section: &quot;s1&quot; }}", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cowork_canvas_open { kind: &quot;plan&quot;, input: { name }, state: { &quot;steps&quot;:", text);
        Assert.Contains($"from: {{ canvasId: {w.Board}, parts: [&quot;s1&quot;] }} }}", text);
    }

    [Fact]
    public async Task TurnInto_IsKeptOnThePostsQuote()
    {
        await using var w = await RetryFlow.Drawn();

        var posted = await (await w.TurnInto(w.Rosa, "diagram", "s1")).Content.ReadFromJsonAsync<JsonElement>();

        var quote = posted.GetProperty("meta").GetProperty("quote");
        Assert.Equal(("diagram", "s1"), (quote.GetProperty("turnInto").GetString(), quote.GetProperty("parts")[0].GetString()));
    }

    [Fact]
    public async Task TurnInto_SomethingOtherThanADiagramOrAPlan_IsRefused()
    {
        await using var w = await RetryFlow.Drawn();

        var r = await w.TurnInto(w.Rosa, "spreadsheet", "s1");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task TurnInto_WithNothingSelected_IsRefused()
    {
        await using var w = await RetryFlow.Drawn();

        var r = await w.TurnInto(w.Rosa, "diagram");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task TurnInto_InAnArchivedThread_IsRefused()
    {
        await using var w = await RetryFlow.Drawn();
        await w.ResearcherIsIdle();
        (await w.Rosa.Http.PostAsync($"/api/threads/{w.T.Thread}/archive", null)).EnsureSuccessStatusCode();

        var r = await w.TurnInto(w.Rosa, "diagram", "s1");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    // ---- the canvas made from the board links back ----

    [Fact]
    public async Task ACanvasOpenedFromTheBoard_SaysWhereItCameFrom()
    {
        await using var w = await RetryFlow.Drawn();
        var (text, error, diagram) = await w.OpensADiagramFrom(w.Board, "s1");
        Assert.False(error, text);

        var from = (await w.Canvas(w.Sam, diagram!.Value)).GetProperty("from");

        Assert.Equal((w.Board, "Retry flow", "s1", "s1"),
            (from.GetProperty("canvasId").GetInt64(), from.GetProperty("title").GetString(), from.GetProperty("parts")[0].GetString(), from.GetProperty("section").GetString()));
    }

    [Fact]
    public async Task ACanvasOpenedFromPartsInOneSection_IsFromThatSection()
    {
        await using var w = await RetryFlow.Drawn();
        var (_, _, diagram) = await w.OpensADiagramFrom(w.Board, "b1", "b3");

        var from = (await w.Canvas(w.Rosa, diagram!.Value)).GetProperty("from");

        Assert.Equal("s1", from.GetProperty("section").GetString());
    }

    [Fact]
    public async Task TheBoard_SaysWhatItsPartsTurnedInto()
    {
        await using var w = await RetryFlow.Drawn();
        var (_, _, diagram) = await w.OpensADiagramFrom(w.Board, "s1");

        var turned = (await w.Canvas(w.Sam, w.Board)).GetProperty("whiteboard").GetProperty("turnedInto")[0];

        Assert.Equal((diagram!.Value, "diagram", "Retry flow", "s1"),
            (turned.GetProperty("canvasId").GetInt64(), turned.GetProperty("kind").GetString(), turned.GetProperty("title").GetString(), turned.GetProperty("section").GetString()));
    }

    [Fact]
    public async Task ACanvasOpenedFromTheBoard_LeavesTheBoardAsItWas()
    {
        await using var w = await RetryFlow.Drawn();
        var docs = w.App.Services.GetRequiredService<SharedDocuments>();
        var before = docs.Open(w.Board).Version;

        await w.OpensADiagramFrom(w.Board, "s1");

        Assert.Equal(before, docs.Open(w.Board).Version);
    }

    [Fact]
    public async Task ACanvasOpenedFromTheBoard_NamedAsText_StillLinksBack()
    {
        await using var w = await RetryFlow.Drawn();
        var (text, error) = await McpCall.Tool(w.App, w.T.Token, CanvasTools.OpenTool, new
        {
            kind = "diagram", input = new { name = "Retry flow" }, from = new { canvasId = w.Board.ToString(), parts = "s1" },
        });
        Assert.False(error, text);
        var diagram = w.App.Events("CanvasOpened").Last().Data.GetProperty("canvasId").GetInt64();

        var from = (await w.Canvas(w.Rosa, diagram)).GetProperty("from");

        Assert.Equal((w.Board, "s1"), (from.GetProperty("canvasId").GetInt64(), from.GetProperty("section").GetString()));
    }

    [Fact]
    public async Task OpeningFromPartsNoLongerOnTheBoard_IsRefused()
    {
        await using var w = await RetryFlow.Drawn();

        var (text, error, _) = await w.OpensADiagramFrom(w.Board, "s9");

        Assert.True(error);
        Assert.Contains("None of s9 is on \"Retry flow\" now", text);
    }

    [Fact]
    public async Task OpeningFromAWhiteboardInAnotherThread_IsRefused()
    {
        await using var w = await RetryFlow.Drawn();
        var other = (await w.Sam.Post(w.T.W.Channel, "Refund flow")).GetProperty("id").GetInt64();
        await w.Sam.Post(w.T.W.Channel, "Sketching it", other);
        var opened = await w.Sam.Http.PostAsJsonAsync($"/api/threads/{other}/whiteboards", new { name = "Refunds" });
        var elsewhere = (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();

        var (text, error, _) = await w.OpensADiagramFrom(elsewhere, "s1");

        Assert.True(error);
        Assert.Contains($"There's no whiteboard {elsewhere} in this thread", text);
    }
}
