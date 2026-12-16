using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YDotNet.Document;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Shared state for canvas packages (writing together, decision 9): a kind whose canvas.json says "state": { "shared": true } is a Yjs
/// document its page keeps, merged and relayed like a document's, with no schema; the page reaches it through the canvas SDK, which the canvas
/// host relays to the app hub.</summary>
public class SharedPackageStateTests
{
    const string NotesManifest = """
        { "id": "notes", "version": "0.1.0", "title": "Notes", "description": "Sticky notes the thread writes at once.",
          "input": { "type": "object", "properties": { "name": { "type": "string" } }, "required": ["name"] }, "key": "/name",
          "state": { "shared": true }, "view": { "frame": "./index.html" } }
        """;

    static readonly Dictionary<string, byte[]> APage = new() { ["index.html"] = Encoding.UTF8.GetBytes("<!doctype html><title>Notes</title>") };

    static CanvasPackage Read(string manifest) => CanvasManifest.Read(JsonNode.Parse(manifest), APage, shipsWithCoWork: false);

    // ---- what canvas.json declares ----

    [Fact]
    public void Read_StateShared_MakesASharedKindWithNoSchema()
    {
        var kind = Read(NotesManifest).Kind;

        Assert.Equal((true, (JsonObject?)null), (kind.Shared, kind.StateSchema));
    }

    [Fact]
    public void Read_SharedStateWithASchema_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => Read(NotesManifest.Replace("\"shared\": true", "\"shared\": true, \"schema\": { \"type\": \"object\" }")));

        Assert.Contains(e.Problems, p => p.StartsWith("a shared state has no schema"));
    }

    [Fact]
    public void Read_AServiceKindWithSharedState_IsRefused()
    {
        var e = Assert.Throws<CanvasManifestException>(() => Read(NotesManifest.Replace("\"frame\": \"./index.html\"", "\"frame\": \"./index.html\", \"service\": true")));

        Assert.Contains("a service kind's state is its service's to give: it can't be shared", e.Problems);
    }

    [Fact]
    public void CheckState_OfASharedKind_RefusesAStateGiven()
    {
        var kind = new FrameCanvas(Read(NotesManifest).Kind);

        Assert.False(kind.CheckState(JsonNode.Parse("""{ "notes": [] }""")).Ok);
    }

    [Fact]
    public void Read_ForAnAgent_SaysTheStateIsntReadOut()
    {
        var kind = new FrameCanvas(Read(NotesManifest).Kind);

        Assert.Contains("isn't read out to agents", kind.Read(new CanvasReading("Retro", JsonNode.Parse("""{ "name": "Retro" }"""), null, 3)));
    }

    // ---- a canvas of it, written through the app hub ----

    /// <summary>Alex installs Notes and turns it on in Checkout app; researcher opens the wall "Retro" (canvas 1) in Rosa's thread.</summary>
    static async Task<ResearcherThread> ARetroWallInRosasThread()
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher open a wall of notes for the retro");
        var files = BoardFiles();
        files.Remove("state.schema.json");
        files["canvas.json"] = NotesManifest;
        (await Install(t.W.Alex, Zip(files))).EnsureSuccessStatusCode();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.ProjectId}/canvas-packages/notes", new { enabled = true })).EnsureSuccessStatusCode();
        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "notes", input = new { name = "Retro" } });
        Assert.False(error, text);
        return t;
    }

    static byte[] ANote(string text)
    {
        using var doc = new Doc();
        var notes = doc.Text("note");
        using (var tx = doc.WriteTransaction()) notes.Insert(tx, 0, text);
        using (var tx = doc.ReadTransaction()) return tx.StateDiffV1(null!);
    }

    [Fact]
    public async Task OpenCanvas_OfASharedPackageKind_SaysItsStateIsShared()
    {
        await using var t = await ARetroWallInRosasThread();

        var wall = await PlanThread.Canvas(t.W.Rosa, 1);

        Assert.Equal((true, true), (wall.GetProperty("shared").GetBoolean(), wall.GetProperty("can").GetProperty("write").GetBoolean()));
    }

    [Fact]
    public async Task Edit_OfASharedPackageKind_ReachesEveryoneElseWhoSeesTheThread()
    {
        await using var t = await ARetroWallInRosasThread();
        var heard = System.Threading.Channels.Channel.CreateUnbounded<long>();
        await using var sams = t.W.Sam.Hub();
        sams.On<JsonElement>("canvas-update", p => heard.Writer.TryWrite(p.GetProperty("canvasId").GetInt64()));
        await sams.StartAsync();
        await sams.InvokeAsync("Subscribe", t.W.Channel);
        await using var rosas = t.W.Rosa.Hub();
        await rosas.StartAsync();

        await rosas.InvokeAsync("Edit", 1L, Convert.ToBase64String(ANote("Ship it on Tuesday")));

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal(1L, await heard.Reader.ReadAsync(cts.Token));
    }

    [Fact]
    public async Task ChangeState_OfASharedPackageKind_IsRefused()
    {
        await using var t = await ARetroWallInRosasThread();

        var res = await PlanThread.Patch(t.W.Rosa, new[] { new { op = "add", path = "/notes", value = Array.Empty<object>() } }, ifVersion: 1, canvas: 1);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task OpenDocument_OfASharedPackageKind_GivesWhatWasWritten()
    {
        await using var t = await ARetroWallInRosasThread();
        await using var rosas = t.W.Rosa.Hub();
        await rosas.StartAsync();
        await rosas.InvokeAsync("Edit", 1L, Convert.ToBase64String(ANote("Ship it on Tuesday")));

        var state = Convert.FromBase64String((await rosas.InvokeAsync<JsonElement>("OpenDocument", 1L)).GetProperty("state").GetString()!);

        using var doc = new Doc();
        var note = doc.Text("note");
        using (var tx = doc.WriteTransaction()) tx.ApplyV1(state);
        using (var tx = doc.ReadTransaction()) Assert.Equal("Ship it on Tuesday", note.String(tx));
    }

    // ---- a reply under it ----

    /// <summary>The wall after Rosa wrote a note in it, recorded: its canvas moved to version 2 (DocumentEdited follows its stream).</summary>
    static async Task<ResearcherThread> ARetroWallRosaWroteIn()
    {
        var t = await ARetroWallInRosasThread();
        await using var rosas = t.W.Rosa.Hub();
        await rosas.StartAsync();
        await rosas.InvokeAsync("Edit", 1L, Convert.ToBase64String(ANote("Ship it on Tuesday")));
        t.W.App.Services.GetRequiredService<SharedDocuments>().FlushAll();
        return t;
    }

    static Task<HttpResponseMessage> RosaQuotesTheWall(ResearcherThread t, int version) =>
        t.W.Rosa.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body = "group these by team", threadId = t.Thread, quote = new { canvasId = 1L, version } });

    [Fact]
    public async Task Reply_QuotingASharedPackageCanvasAsItIsNow_QuotesNoVersionOfIt()
    {
        await using var t = await ARetroWallRosaWroteIn();

        var reply = await RosaQuotesTheWall(t, 0);

        reply.EnsureSuccessStatusCode();
        Assert.Equal(0, (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Reply_QuotingASharedPackageCanvasAtItsCanvasVersion_IsRefused()
    {
        await using var t = await ARetroWallRosaWroteIn();

        var reply = await RosaQuotesTheWall(t, 2);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }
}
