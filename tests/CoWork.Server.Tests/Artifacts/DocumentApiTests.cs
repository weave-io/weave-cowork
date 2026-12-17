using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using YDotNet.Document;
using YDotNet.Document.Options;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Documents for people (writing together, slice 1): opening one in a thread, naming a version (an artifact's document: saving the
/// artifact's next version), what the canvas says about a document, and who wrote what.</summary>
public class DocumentApiTests
{
    static Task<HttpResponseMessage> OpenADocument(Person who, long thread, object input, string? title = null) =>
        who.Http.PostAsJsonAsync($"/api/threads/{thread}/documents", new { title, input });

    static async Task<long> CanvasOf(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
    }

    static Task<HttpResponseMessage> NameAVersion(Person who, long canvas, string? name) =>
        who.Http.PostAsJsonAsync($"/api/canvases/{canvas}/versions", new { name });

    static readonly object TheSpec = new { format = "markdown", source = new { kind = "cowork" }, text = "# Split payments\n\nLet a buyer pay with two cards." };

    // ---- opening ----

    [Fact]
    public async Task OpenADocument_ByAPersonWhoSeesTheThread_StartsFromTheTextTheyGave()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var canvas = await CanvasOf(await OpenADocument(w.Sam, w.Thread, TheSpec, "Split payments spec"));

        Assert.Equal("# Split payments\n\nLet a buyer pay with two cards.", DocumentText.Markdown(w.Docs.Open(canvas).State).Trim());
    }

    [Fact]
    public async Task OpenADocument_KeepsItsTextOutOfItsInput()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var canvas = await CanvasOf(await OpenADocument(w.Sam, w.Thread, TheSpec, "Split payments spec"));

        Assert.DoesNotContain("text", w.App.Sql().ExecuteScalar<string>("SELECT input FROM canvases WHERE id=@canvas", new { canvas }));
    }

    [Fact]
    public async Task OpenADocument_InAThreadTheyDontSee_IsRefusedAsIfThereWereNone()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = (await w.Alex.Post(leads, "The Q4 budget")).GetProperty("id").GetInt64();

        var r = await OpenADocument(w.Rosa, budget, TheSpec);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    // ---- named versions ----

    [Fact]
    public async Task NameAVersion_RecordsTheDocumentsTextThen_WhatsTypedButNotYetRecordedIncluded()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var (state, _) = await w.RosasBrowser.Open(w.Document);
        using var rosa = Editor.From(state);
        await w.RosasBrowser.Edit(w.Document, rosa.Type("export const split = 2"));

        (await NameAVersion(w.Sam, w.Document, "Ready for review")).EnsureSuccessStatusCode();

        var named = Assert.Single(w.App.Events("DocumentVersionNamed"));
        Assert.Equal((1L, "Ready for review", "export const split = 2"), (named.Long("number"), named.Str("name"), named.Str("text")));
    }

    [Fact]
    public async Task NameAVersion_Again_IsTheNextNumber()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        (await NameAVersion(w.Sam, w.Document, "First cut")).EnsureSuccessStatusCode();

        var r = await NameAVersion(w.Rosa, w.Document, "Ready for review");

        Assert.Equal(2, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("number").GetInt32());
    }

    [Fact]
    public async Task NameAVersion_WithNoName_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var r = await NameAVersion(w.Sam, w.Document, "  ");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task NameAVersion_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        w.ArchiveTheThread();

        var r = await NameAVersion(w.Rosa, w.Document, "Ready for review");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task TheCanvas_OfADocumentInAnArchivedThread_SaysItCantBeWrittenAndWhy()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        w.ArchiveTheThread();

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}");

        Assert.Equal((false, true), (view.GetProperty("can").GetProperty("write").GetBoolean(), view.GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task TheCanvas_OfADocumentInAnOpenThread_IsWrittenByEveryoneWhoSeesIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var view = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}");

        Assert.Equal((true, false), (view.GetProperty("can").GetProperty("write").GetBoolean(), view.GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task TheCanvas_OfADocument_ListsItsNamedVersions()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        (await NameAVersion(w.Sam, w.Document, "Ready for review")).EnsureSuccessStatusCode();

        var doc = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}")).GetProperty("document");

        var v = Assert.Single(doc.GetProperty("versions").EnumerateArray());
        Assert.Equal((1, "Ready for review", w.Sam.Id), (v.GetProperty("number").GetInt32(), v.GetProperty("name").GetString(), v.GetProperty("by").GetInt64()));
    }

    [Fact]
    public async Task TheCanvas_AtANamedVersion_GivesItsText()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var (state, _) = await w.RosasBrowser.Open(w.Document);
        using var rosa = Editor.From(state);
        await w.RosasBrowser.Edit(w.Document, rosa.Type("export const split = 2"));
        var named = await (await NameAVersion(w.Sam, w.Document, "Ready for review")).Content.ReadFromJsonAsync<JsonElement>();
        await w.RosasBrowser.Edit(w.Document, rosa.Type(" // and more"));

        var doc = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Document}?version={named.GetProperty("version").GetInt32()}")).GetProperty("document");

        Assert.Equal("export const split = 2", doc.GetProperty("text").GetString());
    }

    // ---- an artifact's document ----

    [Fact]
    public async Task NameAVersion_OfAnArtifactsDocument_SavesTheArtifactsNextVersionByWhoeverNamedIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var artifact = await AnArtifactShown(w, "specs/split-payments.md", "# Split payments\n\nTwo cards.");
        var canvas = await CanvasOf(await OpenADocument(w.Rosa, w.Thread, new { source = new { kind = "artifact", artifact } }));

        (await NameAVersion(w.Sam, canvas, "Ready for review")).EnsureSuccessStatusCode();

        var published = w.App.Events("ArtifactPublished")[^1];
        Assert.Equal((2L, w.Sam.Id), (published.Long("version"), published.ActorId!.Value));
    }

    [Fact]
    public async Task NameAVersion_OfAnArtifactsDocument_SavesTheDocumentsTextAsTheArtifactsFile()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var artifact = await AnArtifactShown(w, "specs/split-payments.md", "# Split payments\n\nTwo cards.");
        var canvas = await CanvasOf(await OpenADocument(w.Rosa, w.Thread, new { source = new { kind = "artifact", artifact } }));

        (await NameAVersion(w.Sam, canvas, "Ready for review")).EnsureSuccessStatusCode();

        var sha = w.App.Sql().ExecuteScalar<string>("SELECT sha256 FROM artifact_files WHERE artifact_id=@artifact AND version=2", new { artifact });
        Assert.Equal("# Split payments\n\nTwo cards.", File.ReadAllText(w.App.Services.GetRequiredService<ArtifactStore>().PathOf(sha)).Trim());
    }

    /// <summary>researcher's artifact in Rosa's thread, as cowork_show records it: its file stored, ArtifactPublished on the thread's stream.</summary>
    static async Task<long> AnArtifactShown(SplitPaymentsSpec w, string path, string text)
    {
        var blobs = w.App.Services.GetRequiredService<ArtifactStore>();
        var (sha, size) = await blobs.Save(new MemoryStream(Encoding.UTF8.GetBytes(text)), 1024 * 1024);
        var store = w.App.Services.GetRequiredService<IEventStore>();
        long artifactId = 0;
        store.Append(ctx =>
        {
            artifactId = ctx.NextId("artifacts");
            return [new NewEvent($"thread-{w.Thread}", "ArtifactPublished", new
            {
                artifactId, version = 1, agentId = w.Alex.Id, channelId = w.Channel, projectId = (long?)null, path, entry = path, title = "Split payments spec",
                kind = "markdown", size, postId = ctx.NextId("posts"), open = "card", files = new[] { new { path, sha256 = sha, size, type = "text/markdown" } },
            }, w.Alex.Id)];
        });
        blobs.Unpin([sha]);
        return artifactId;
    }

    // ---- who wrote what ----

    [Fact]
    public async Task Edit_RecordsTheYjsClientItCarried_AsItsAuthors()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosa = new Doc(new DocOptions { Id = 4242 });
        var code = rosa.Text(DocumentText.CodeName);
        using (var tx = rosa.WriteTransaction()) code.Insert(tx, 0, "export const split = 2");
        byte[] update; using (var tx = rosa.ReadTransaction()) update = tx.StateDiffV1(null!);
        await w.RosasBrowser.Edit(w.Document, update);

        w.Docs.FlushAll();

        Assert.Equal(w.Rosa.Id, w.App.Sql().ExecuteScalar<long>("SELECT member_id FROM document_authors WHERE canvas_id=@id AND client_id=4242", new { id = w.Document }));
    }

    [Fact]
    public async Task OpenADocument_FromAnArtifact_SaysItsTextWasWrittenByWhoeverPublishedIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var artifact = await AnArtifactShown(w, "specs/split-payments.md", "# Split payments\n\nTwo cards.");

        var canvas = await CanvasOf(await OpenADocument(w.Rosa, w.Thread, new { source = new { kind = "artifact", artifact } }));

        Assert.Equal([w.Alex.Id], w.App.Sql().Query<long>("SELECT DISTINCT member_id FROM document_authors WHERE canvas_id=@canvas", new { canvas }));
    }

    [Fact]
    public async Task OpenDocument_SaysWhoWroteWhat_BeforeItsRecorded()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosa = new Doc(new DocOptions { Id = 4242 });
        var code = rosa.Text(DocumentText.CodeName);
        using (var tx = rosa.WriteTransaction()) code.Insert(tx, 0, "export const split = 2");
        byte[] update; using (var tx = rosa.ReadTransaction()) update = tx.StateDiffV1(null!);
        await w.RosasBrowser.Edit(w.Document, update);

        var authors = (await w.SamsBrowser.Hub.InvokeAsync<JsonElement>("OpenDocument", w.Document)).GetProperty("authors");

        Assert.Equal(w.Rosa.Id, authors.GetProperty("4242").GetInt64());
    }
}
