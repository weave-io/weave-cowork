using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YDotNet.Document;
using YDotNet.Document.Cells;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Rosa's thread "Retry a declined card" in #checkout-app, where Sam takes part, with the whiteboard "Retry flow"; and Alex's private
/// #leads, which Rosa doesn't see.</summary>
sealed class BoardInAThread : IAsyncDisposable
{
    public required TestApp App; public required Person Alex, Rosa, Sam; public required long Channel, Thread, Board;

    /// <summary>A 1×1 PNG, as a browser pastes one.</summary>
    public static readonly byte[] APng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    public static async Task<BoardInAThread> RetryFlow()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
        var channel = await alex.Channel("checkout-app");
        var thread = (await rosa.Post(channel, "Retry a declined card")).GetProperty("id").GetInt64();
        await sam.Post(channel, "Sketching it with you", thread);
        var opened = await rosa.Http.PostAsJsonAsync($"/api/threads/{thread}/whiteboards", new { name = "Retry flow" });
        opened.EnsureSuccessStatusCode();
        var board = (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        return new BoardInAThread { App = app, Alex = alex, Rosa = rosa, Sam = sam, Channel = channel, Thread = thread, Board = board };
    }

    /// <summary>Alex's whiteboard "Budget", in a thread of the private #leads, which Rosa and Sam don't see.</summary>
    public async Task<long> AlexsBoardInPrivateLeads()
    {
        var leads = await Alex.Channel("leads", priv: true);
        var budget = (await Alex.Post(leads, "The Q4 budget")).GetProperty("id").GetInt64();
        await Alex.Post(leads, "40k", budget);
        var opened = await Alex.Http.PostAsJsonAsync($"/api/threads/{budget}/whiteboards", new { name = "Budget" });
        opened.EnsureSuccessStatusCode();
        return (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
    }

    public Task<HttpResponseMessage> PutAnImage(Person who, byte[] bytes, string name, long? board = null) =>
        who.Http.PostAsync($"/api/canvases/{board ?? Board}/whiteboard/images", new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", name } });

    public Task<HttpResponseMessage> PostAPicture(Person who, string title) =>
        who.Http.PostAsync($"/api/canvases/{Board}/whiteboard/pictures", new MultipartFormDataContent { { new StringContent(title), "title" }, { new ByteArrayContent(APng), "file", "happy-path.png" } });

    public static async Task<long> ArtifactOf(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("artifactId").GetInt64();
    }

    /// <summary>A sticky, as the browser's layout writes it: the update one browser sends.</summary>
    public static string ASticky(string id, string text)
    {
        using var doc = new Doc();
        var parts = doc.Map(WhiteboardLayout.PartsName);
        using (var tx = doc.WriteTransaction())
            parts.Insert(tx, id, Input.Map(new Dictionary<string, Input>
            {
                ["kind"] = Input.String("sticky"), ["text"] = Input.String(text),
                ["x"] = Input.Double(100), ["y"] = Input.Double(80), ["w"] = Input.Double(170), ["h"] = Input.Double(130),
            }));
        using var read = doc.ReadTransaction();
        return Convert.ToBase64String(read.StateDiffV1(null!));
    }

    /// <summary>What someone draws on the board from their browser.</summary>
    public async Task Draws(Person who, string update)
    {
        await using var hub = who.Hub();
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", Channel);
        await hub.InvokeAsync("Edit", Board, update);
    }

    /// <summary>CoWork archives the thread, as its timers do for a quiet one.</summary>
    public void Archive() => App.Services.GetRequiredService<IEventStore>().Append(ctx =>
    {
        var batch = new Batch();
        Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, Thread, null, "quiet"));
        return batch.Events;
    });

    public ValueTask DisposeAsync() { App.Dispose(); return ValueTask.CompletedTask; }
}

/// <summary>Pictures a whiteboard brings into its thread (slice 3, decisions 7 and 8): an image dropped on the board, and a section posted to
/// the thread, each an artifact of the board's thread by the person, so whoever can't see the thread can't open it.</summary>
public class WhiteboardPicturesTests
{
    [Fact]
    public async Task PutAnImage_IsAnArtifactOfTheBoardsThread_ShownByThePerson()
    {
        await using var w = await BoardInAThread.RetryFlow();

        var artifact = await BoardInAThread.ArtifactOf(await w.PutAnImage(w.Rosa, BoardInAThread.APng, "office whiteboard.png"));

        var row = w.App.Sql().QueryFirst<(long ThreadId, long AgentId, string Kind)>("SELECT thread_id, agent_id, kind FROM artifacts WHERE id=@artifact", new { artifact });
        Assert.Equal((w.Thread, w.Rosa.Id, "image"), (row.ThreadId, row.AgentId, row.Kind));
    }

    [Fact]
    public async Task AnImage_SomeoneWhoSeesTheThread_OpensItAsAnImage()
    {
        await using var w = await BoardInAThread.RetryFlow();
        var artifact = await BoardInAThread.ArtifactOf(await w.PutAnImage(w.Rosa, BoardInAThread.APng, "office-whiteboard.png"));

        var r = await w.Sam.Http.GetAsync($"/api/artifacts/{artifact}/versions/1/image");

        Assert.Equal((HttpStatusCode.OK, "image/png"), (r.StatusCode, r.Content.Headers.ContentType?.MediaType));
    }

    [Fact]
    public async Task AnImage_SomeoneWhoCantSeeTheThread_CantOpenIt()
    {
        await using var w = await BoardInAThread.RetryFlow();
        var board = await w.AlexsBoardInPrivateLeads();
        var artifact = await BoardInAThread.ArtifactOf(await w.PutAnImage(w.Alex, BoardInAThread.APng, "q4.png", board));

        var r = await w.Rosa.Http.GetAsync($"/api/artifacts/{artifact}/versions/1/image");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task PutAnImage_OnABoardInAThreadTheyDontSee_IsRefused()
    {
        await using var w = await BoardInAThread.RetryFlow();
        var board = await w.AlexsBoardInPrivateLeads();

        var r = await w.PutAnImage(w.Rosa, BoardInAThread.APng, "mine.png", board);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task PutAnImage_ThatIsntARasterImage_IsRefused_WhateverItsName()
    {
        await using var w = await BoardInAThread.RetryFlow();

        var r = await w.PutAnImage(w.Rosa, "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray(), "drawing.png");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task PutAnImage_TakesTheExtensionItsBytesSay()
    {
        await using var w = await BoardInAThread.RetryFlow();

        var r = await w.PutAnImage(w.Rosa, BoardInAThread.APng, "office-whiteboard.jpg");

        Assert.Equal("office-whiteboard.png", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("entry").GetString());
    }

    [Fact]
    public async Task PutAnImage_InAnArchivedThread_IsRefused()
    {
        await using var w = await BoardInAThread.RetryFlow();
        w.Archive();

        var r = await w.PutAnImage(w.Rosa, BoardInAThread.APng, "late.png");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task PostAPicture_IsACardInTheThread_ByThePerson_WithItsTitle()
    {
        await using var w = await BoardInAThread.RetryFlow();

        var artifact = await BoardInAThread.ArtifactOf(await w.PostAPicture(w.Rosa, "Happy path · Retry flow, version “Agreed with support”"));

        var card = w.App.Sql().QueryFirst<(long ThreadId, long AuthorId, string Body)>(
            "SELECT thread_id, author_id, body FROM posts WHERE kind='artifact' AND json_extract(meta,'$.artifactId')=@artifact", new { artifact });
        Assert.Equal((w.Thread, w.Rosa.Id, "Happy path · Retry flow, version “Agreed with support”"), card);
    }

    [Fact]
    public async Task PostAPicture_InAnArchivedThread_IsRefused()
    {
        await using var w = await BoardInAThread.RetryFlow();
        w.Archive();

        var r = await w.PostAPicture(w.Rosa, "Happy path · Retry flow");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Theory]
    [InlineData("iVBORw0KGgo=", "image/png")]
    [InlineData("/9j/4AAQ", "image/jpeg")]
    [InlineData("R0lGODlhAQ==", "image/gif")]
    [InlineData("UklGRiQAAABXRUJQVlA4", "image/webp")]
    [InlineData("PHN2Zz48L3N2Zz4=", null)]
    public void TypeOf_TellsAnImageByItsBytes(string bytes, string? type)
    {
        Assert.Equal(type, WhiteboardPictures.TypeOf(Convert.FromBase64String(bytes)));
    }
}
