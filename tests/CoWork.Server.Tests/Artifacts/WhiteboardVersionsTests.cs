using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A whiteboard's named versions (slice 3, decision 8), as a document's: a name anyone who sees the thread gives the board as it is, which
/// the version picker lists and opens read only, as the board was then.</summary>
public class WhiteboardVersionsTests
{
    static Task<HttpResponseMessage> NameVersion(BoardInAThread w, Person who, string name) =>
        who.Http.PostAsJsonAsync($"/api/canvases/{w.Board}/versions", new { name });

    static async Task<int> Named(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
    }

    [Fact]
    public async Task NameVersion_OfABoard_IsAmongItsVersions_WithWhoNamedIt()
    {
        await using var w = await BoardInAThread.RetryFlow();
        await w.Draws(w.Sam, BoardInAThread.ASticky("n1", "Customers get 3 emails for one decline"));

        await Named(await NameVersion(w, w.Rosa, "Agreed with support"));

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Board}");
        var named = view.GetProperty("whiteboard").GetProperty("versions").EnumerateArray().Single();
        Assert.Equal(("Agreed with support", w.Rosa.Id), (named.GetProperty("name").GetString(), named.GetProperty("by").GetInt64()));
    }

    [Fact]
    public async Task ANamedVersion_ReadsBackAsTheBoardWasThen_AfterItChanges()
    {
        await using var w = await BoardInAThread.RetryFlow();
        await w.Draws(w.Sam, BoardInAThread.ASticky("n1", "Customers get 3 emails for one decline"));
        var version = await Named(await NameVersion(w, w.Rosa, "Agreed with support"));
        await w.Draws(w.Sam, BoardInAThread.ASticky("n2", "Support can't see which retry failed"));

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Board}?version={version}");

        var then = WhiteboardLayout.Read(Convert.FromBase64String(view.GetProperty("whiteboard").GetProperty("state").GetString()!));
        Assert.Equal(["n1"], then.Select(p => p.Id));
    }

    [Fact]
    public async Task NameVersion_RecordsTheBoardAsItsLines()
    {
        await using var w = await BoardInAThread.RetryFlow();
        await w.Draws(w.Sam, BoardInAThread.ASticky("n1", "Customers get 3 emails for one decline"));

        await Named(await NameVersion(w, w.Rosa, "Agreed with support"));

        var text = w.App.Sql().ExecuteScalar<string>("SELECT text FROM document_versions WHERE canvas_id=@b", new { b = w.Board });
        Assert.Equal("sticky n1 yellow \"Customers get 3 emails for one decline\" at 100,80 size 170x130\n", text);
    }

    [Fact]
    public async Task NameVersion_InAnArchivedThread_IsRefused()
    {
        await using var w = await BoardInAThread.RetryFlow();
        w.Archive();

        var r = await NameVersion(w, w.Rosa, "Too late");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task NameVersion_BySomeoneWhoDoesntSeeTheThread_IsNoSuchCanvas()
    {
        await using var w = await BoardInAThread.RetryFlow();
        var board = await w.AlexsBoardInPrivateLeads();

        var r = await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{board}/versions", new { name = "Mine now" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
