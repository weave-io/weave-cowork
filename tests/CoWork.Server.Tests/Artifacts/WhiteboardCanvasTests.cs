using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YDotNet.Document;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The Whiteboard kind (ideas/whiteboard, slice 1): opened in a thread by its name, which keys it there; an empty board to start; drawn
/// on by everyone who sees the thread (and nobody else); read only once its thread is archived.</summary>
public class WhiteboardCanvasTests
{
    sealed class RetryThread : IAsyncDisposable
    {
        public required TestApp App; public required Person Alex, Rosa, Sam; public required long Channel, Thread;
        public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();

        public static async Task<RetryThread> StartedByRosa()
        {
            var app = new TestApp();
            var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
            var channel = await alex.Channel("checkout-app");
            var thread = (await rosa.Post(channel, "Retry a declined card")).GetProperty("id").GetInt64();
            await sam.Post(channel, "Sketching it with you", thread);
            return new RetryThread { App = app, Alex = alex, Rosa = rosa, Sam = sam, Channel = channel, Thread = thread };
        }

        public Task<HttpResponseMessage> OpenAWhiteboard(Person who, string? name, long? thread = null) =>
            who.Http.PostAsJsonAsync($"/api/threads/{thread ?? Thread}/whiteboards", new { name });

        public async Task<long> RetryFlowOpenedBy(Person who)
        {
            var r = await OpenAWhiteboard(who, "Retry flow");
            r.EnsureSuccessStatusCode();
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        }

        /// <summary>CoWork archives the thread, as its timers do for a quiet one.</summary>
        public Task Archive()
        {
            App.Services.GetRequiredService<IEventStore>().Append(ctx =>
            {
                var batch = new Batch();
                Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, Thread, null, "quiet"));
                return batch.Events;
            });
            return Task.CompletedTask;
        }

        public async Task<HubConnection> BrowserOf(Person who)
        {
            var hub = who.Hub();
            await hub.StartAsync();
            await hub.InvokeAsync("Subscribe", Channel);
            return hub;
        }

        public ValueTask DisposeAsync() { App.Dispose(); return ValueTask.CompletedTask; }
    }

    /// <summary>A sticky, as the browser's layout writes it: the update one browser sends.</summary>
    static string ASticky(string id, string text)
    {
        using var doc = new Doc();
        var parts = doc.Map(WhiteboardLayout.PartsName);
        using (var tx = doc.WriteTransaction())
        {
            parts.Insert(tx, id, YDotNet.Document.Cells.Input.Map(new Dictionary<string, YDotNet.Document.Cells.Input>
            {
                ["kind"] = YDotNet.Document.Cells.Input.String("sticky"), ["text"] = YDotNet.Document.Cells.Input.String(text),
                ["x"] = YDotNet.Document.Cells.Input.Double(100), ["y"] = YDotNet.Document.Cells.Input.Double(80),
                ["w"] = YDotNet.Document.Cells.Input.Double(170), ["h"] = YDotNet.Document.Cells.Input.Double(130),
            }));
        }
        using var read = doc.ReadTransaction();
        return Convert.ToBase64String(read.StateDiffV1(null!));
    }

    // ---- opening ----

    [Fact]
    public async Task OpenAWhiteboard_ByAPersonWhoSeesTheThread_IsAnEmptyBoardTitledByItsName()
    {
        await using var w = await RetryThread.StartedByRosa();

        var canvas = await w.RetryFlowOpenedBy(w.Rosa);

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}");
        Assert.Equal(("whiteboard", "Retry flow", true), (view.GetProperty("kind").GetString(), view.GetProperty("title").GetString(), view.GetProperty("shared").GetBoolean()));
        Assert.Empty(WhiteboardLayout.Read(w.Docs.Open(canvas).State));
    }

    [Fact]
    public async Task OpenAWhiteboard_WithANameAlreadyOpenInTheThread_OpensThatOne()
    {
        await using var w = await RetryThread.StartedByRosa();
        var rosas = await w.RetryFlowOpenedBy(w.Rosa);

        var r = await w.OpenAWhiteboard(w.Sam, "  Retry   flow ");

        var again = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((rosas, true), (again.GetProperty("canvasId").GetInt64(), again.GetProperty("existing").GetBoolean()));
    }

    [Fact]
    public async Task OpenAWhiteboard_WithNoName_IsRefused()
    {
        await using var w = await RetryThread.StartedByRosa();

        var r = await w.OpenAWhiteboard(w.Rosa, "  ");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task OpenAWhiteboard_InAThreadTheyDontSee_IsRefusedAsIfThereWereNone()
    {
        await using var w = await RetryThread.StartedByRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = (await w.Alex.Post(leads, "The Q4 budget")).GetProperty("id").GetInt64();

        var r = await w.OpenAWhiteboard(w.Rosa, "Budget", budget);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task OpenAWhiteboard_InAnArchivedThread_IsRefused()
    {
        await using var w = await RetryThread.StartedByRosa();
        await w.Archive();

        var r = await w.OpenAWhiteboard(w.Rosa, "Retry flow");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task CanvasKinds_HaveTheWhiteboard_BuiltInAndShared()
    {
        await using var w = await RetryThread.StartedByRosa();

        var kinds = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/canvas-kinds");

        var whiteboard = kinds.EnumerateArray().Single(k => k.GetProperty("id").GetString() == "whiteboard");
        Assert.Equal(("built-in", true, "/name"), (whiteboard.GetProperty("drawn").GetString(), whiteboard.GetProperty("shared").GetBoolean(), whiteboard.GetProperty("key").GetString()));
    }

    // ---- drawing ----

    [Fact]
    public async Task Edit_BySomeoneWhoSeesTheThread_IsOnTheBoard()
    {
        await using var w = await RetryThread.StartedByRosa();
        var canvas = await w.RetryFlowOpenedBy(w.Rosa);
        await using var sams = await w.BrowserOf(w.Sam);

        await sams.InvokeAsync("Edit", canvas, ASticky("n1", "Customers get 3 emails for one decline"));

        Assert.Equal("Customers get 3 emails for one decline", Assert.Single(WhiteboardLayout.Read(w.Docs.Open(canvas).State)).Text);
    }

    [Fact]
    public async Task Edit_BySomeoneWhoDoesntSeeTheThread_IsRefused()
    {
        await using var w = await RetryThread.StartedByRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = (await w.Alex.Post(leads, "The Q4 budget")).GetProperty("id").GetInt64();
        await w.Alex.Post(leads, "40k", budget);
        var board = (await (await w.OpenAWhiteboard(w.Alex, "Budget", budget)).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        await using var rosas = await w.BrowserOf(w.Rosa);

        var refused = await Assert.ThrowsAsync<HubException>(() => rosas.InvokeAsync("Edit", board, ASticky("n1", "Double it")));

        Assert.Contains($"There's no canvas {board}", refused.Message);
    }

    [Fact]
    public async Task Edit_InAnArchivedThread_IsRefusedAsTheBoardIsReadOnly()
    {
        await using var w = await RetryThread.StartedByRosa();
        var canvas = await w.RetryFlowOpenedBy(w.Rosa);
        await w.Archive();
        await using var sams = await w.BrowserOf(w.Sam);

        var refused = await Assert.ThrowsAsync<HubException>(() => sams.InvokeAsync("Edit", canvas, ASticky("n1", "too late")));

        Assert.Contains("read only: its thread is archived", refused.Message);
    }

    [Fact]
    public async Task OpenDocument_InAnArchivedThread_StillGivesTheBoardToLookAt()
    {
        await using var w = await RetryThread.StartedByRosa();
        var canvas = await w.RetryFlowOpenedBy(w.Rosa);
        await using (var sams = await w.BrowserOf(w.Sam)) await sams.InvokeAsync("Edit", canvas, ASticky("n1", "Support can't see which retry failed"));
        await w.Archive();
        await using var rosas = await w.BrowserOf(w.Rosa);

        var opened = await rosas.InvokeAsync<JsonElement>("OpenDocument", canvas);

        Assert.Single(WhiteboardLayout.Read(Convert.FromBase64String(opened.GetProperty("state").GetString()!)));
    }

    [Fact]
    public async Task CanvasView_InAnArchivedThread_SaysItCantBeWrittenAndWhy()
    {
        await using var w = await RetryThread.StartedByRosa();
        var canvas = await w.RetryFlowOpenedBy(w.Rosa);
        await w.Archive();

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}");

        Assert.Equal((false, true), (view.GetProperty("can").GetProperty("write").GetBoolean(), view.GetProperty("whiteboard").GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task CanvasView_InAnOpenThread_LetsEveryoneWhoSeesItDraw()
    {
        await using var w = await RetryThread.StartedByRosa();
        var canvas = await w.RetryFlowOpenedBy(w.Rosa);

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}");

        Assert.Equal((true, false), (view.GetProperty("can").GetProperty("write").GetBoolean(), view.GetProperty("whiteboard").GetProperty("archived").GetBoolean()));
    }
}
