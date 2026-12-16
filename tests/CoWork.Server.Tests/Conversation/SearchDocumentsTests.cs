using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Search finds documents and artifacts (Library, slice 1): a document by its title and its latest named version's text, an artifact
/// by its latest version that isn't redacted, each visible as its channel is.</summary>
public class SearchDocumentsTests
{
    const string PricingText = "# Pricing and packaging v3\n\nTeam seats are €12 a month, billed yearly.";

    internal sealed record Pricing(TestApp App, Person Alex, Person Rosa, Person Sam, long PricingChannel, long Thread, long Document) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() { App.Dispose(); return ValueTask.CompletedTask; }
    }

    /// <summary>Lumen Labs with Alex (admin), Rosa and Sam: in #pricing, Rosa's thread "Packaging v3 sign-off" with the document "Pricing and
    /// packaging v3" (Sam replied, so it's a thread), whose version 1 is named "Ready for sign-off".</summary>
    internal static async Task<Pricing> PackagingV3NamedByRosa(TestApp? app = null)
    {
        app ??= new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
        var pricing = await alex.Channel("pricing");
        var thread = (await rosa.Post(pricing, "Packaging v3 sign-off")).GetProperty("id").GetInt64();
        await sam.Post(pricing, "Let's write it up", thread);
        var document = await OpenADocument(rosa, thread, "Pricing and packaging v3", PricingText);
        await NameAVersion(rosa, document, "Ready for sign-off");
        return new Pricing(app, alex, rosa, sam, pricing, thread, document);
    }

    /// <summary><see cref="PackagingV3NamedByRosa"/>, and in Alex's private #leads (Sam isn't in it) the document "Discount ladder", named.</summary>
    internal static async Task<(Pricing W, long Ladder)> PackagingV3AndAPrivateDiscountLadder(TestApp? app = null)
    {
        var w = await PackagingV3NamedByRosa(app);
        var leads = await w.Alex.Channel("leads", priv: true);
        var thread = (await w.Alex.Post(leads, "Partner pricing")).GetProperty("id").GetInt64();
        await w.Alex.Post(leads, "A ladder, first", thread);
        var ladder = await OpenADocument(w.Alex, thread, "Discount ladder", "Partners get a wholesale discount on yearly seats.");
        await NameAVersion(w.Alex, ladder, "Draft");
        return (w, ladder);
    }

    internal static async Task<long> OpenADocument(Person who, long thread, string title, string text)
    {
        var r = await who.Http.PostAsJsonAsync($"/api/threads/{thread}/documents", new { title, input = new { format = "markdown", source = new { kind = "cowork" }, text } });
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
    }

    internal static async Task NameAVersion(Person who, long document, string name) =>
        (await who.Http.PostAsJsonAsync($"/api/canvases/{document}/versions", new { name })).EnsureSuccessStatusCode();

    /// <summary><paramref name="who"/> changes the document's words <paramref name="find"/> to <paramref name="replace"/>.</summary>
    internal static async Task Change(Pricing w, Person who, string find, string replace)
    {
        var docs = w.App.Services.GetRequiredService<SharedDocuments>();
        var change = DocumentChanges.Apply(docs.Open(w.Document).State, "markdown", new QuotedChange(find, replace));
        await docs.Edit(w.Document, new CanvasActor(who.Id), change.Update, fromConnection: null);
    }

    internal static Task<JsonElement> Find(Person p, string q) => p.Http.GetFromJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(q)}");
    static JsonElement[] Documents(JsonElement r) => r.GetProperty("documents").GetProperty("items").EnumerateArray().ToArray();
    internal static long[] CanvasesFound(JsonElement r) => Documents(r).Where(d => d.GetProperty("kind").GetString() == "document").Select(d => d.GetProperty("canvasId").GetInt64()).ToArray();
    static long[] ArtifactsFound(JsonElement r) => Documents(r).Where(d => d.GetProperty("kind").GetString() == "artifact").Select(d => d.GetProperty("artifactId").GetInt64()).ToArray();
    static string Plain(string? s) => (s ?? "").Replace("\u0002", "").Replace("\u0003", "");

    /// <summary>Every row of the search index, as text.</summary>
    static string IndexRows(TestApp app)
    {
        using var c = app.Sql();
        return string.Join("\n", c.Query("SELECT d.*, f.title, f.body FROM search_docs d LEFT JOIN search_fts f ON f.rowid=d.id ORDER BY d.id").Select(r => JsonSerializer.Serialize((IDictionary<string, object>)r)));
    }

    // ---- documents ----

    [Fact]
    public async Task Search_ForAWordInADocumentsTitle_FindsTheDocument()
    {
        await using var w = await PackagingV3NamedByRosa();

        var r = await Find(w.Sam, "packaging");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ForAWordInADocumentsNamedVersion_FindsTheDocument()
    {
        await using var w = await PackagingV3NamedByRosa();

        var r = await Find(w.Sam, "yearly");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ForAWordTypedSinceTheLastNamedVersion_DoesNotFindTheDocument()
    {
        await using var w = await PackagingV3NamedByRosa();
        await Change(w, w.Rosa, "billed yearly", "billed quarterly");

        var r = await Find(w.Sam, "quarterly");

        Assert.Empty(CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ForTheOlderVersionsWords_AfterANewerVersionIsNamed_DoesNotFindTheDocument()
    {
        await using var w = await PackagingV3NamedByRosa();
        await Change(w, w.Rosa, "billed yearly", "billed quarterly");
        await NameAVersion(w.Rosa, w.Document, "Quarterly billing");

        var r = await Find(w.Sam, "yearly");

        Assert.Empty(CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ForTheNewerVersionsWords_FindsTheDocumentOnce()
    {
        await using var w = await PackagingV3NamedByRosa();
        await Change(w, w.Rosa, "billed yearly", "billed quarterly");
        await NameAVersion(w.Rosa, w.Document, "Quarterly billing");

        var r = await Find(w.Sam, "quarterly");

        Assert.Equal(new[] { w.Document }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_FindingADocument_SaysWhereToOpenIt()
    {
        await using var w = await PackagingV3NamedByRosa();

        var d = Documents(await Find(w.Sam, "packaging"))[0];

        Assert.Equal((w.Thread, w.PricingChannel, "pricing", "Pricing and packaging v3"),
            (d.GetProperty("threadId").GetInt64(), d.GetProperty("channelId").GetInt64(), d.GetProperty("channelName").GetString(), Plain(d.GetProperty("title").GetString())));
    }

    [Fact]
    public async Task Search_FindingADocument_SaysItsLatestNamedVersion()
    {
        await using var w = await PackagingV3NamedByRosa();
        await Change(w, w.Rosa, "billed yearly", "billed quarterly");
        await NameAVersion(w.Rosa, w.Document, "Quarterly billing");

        var v = Documents(await Find(w.Sam, "packaging"))[0].GetProperty("version");

        Assert.Equal((2, "Quarterly billing"), (v.GetProperty("number").GetInt32(), v.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task Search_ForAWordInAnOpenedButUnnamedDocument_FindsNothing()
    {
        await using var w = await PackagingV3NamedByRosa();
        await OpenADocument(w.Rosa, w.Thread, "Launch checklist", "Tell the resellers.");

        var r = await Find(w.Sam, "resellers");

        Assert.Equal(0, r.GetProperty("documents").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Search_ForADocumentInAPrivateChannel_BySomeoneOutsideIt_FindsNothing()
    {
        var (w, _) = await PackagingV3AndAPrivateDiscountLadder();
        await using var _w = w;

        var r = await Find(w.Sam, "wholesale");

        Assert.Equal(0, r.GetProperty("documents").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Search_ForADocumentInAPrivateChannel_BySomeoneInIt_FindsIt()
    {
        var (w, ladder) = await PackagingV3AndAPrivateDiscountLadder();
        await using var _w = w;

        var r = await Find(w.Alex, "wholesale");

        Assert.Equal(new[] { ladder }, CanvasesFound(r));
    }

    [Fact]
    public async Task Search_ForWordsInADocument_ListsDocumentsAfterOutcomesAndBeforeThreads()
    {
        await using var w = await PackagingV3NamedByRosa();

        var r = await Find(w.Sam, "packaging");

        Assert.Equal(new[] { "empty", "query", "outcomes", "documents", "threads", "messages" }, r.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Search_IsThread_LeavesDocumentsOut()
    {
        await using var w = await PackagingV3NamedByRosa();

        var r = await Find(w.Sam, "packaging is:thread");

        Assert.Equal(0, r.GetProperty("documents").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task DeleteChannel_TakesItsDocumentsOutOfSearch()
    {
        await using var w = await PackagingV3NamedByRosa();

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.PricingChannel}")).EnsureSuccessStatusCode();

        Assert.Equal(0, (await Find(w.Alex, "packaging")).GetProperty("documents").GetProperty("total").GetInt32());
    }

    // ---- artifacts ----

    [Fact]
    public async Task Search_ForAnArtifactsTitle_FindsTheArtifact()
    {
        await using var t = await APageShownTwice();

        var r = await Find(t.W.Rosa, "tax APIs compared");

        Assert.Equal(new[] { 1L }, ArtifactsFound(r));
    }

    [Fact]
    public async Task Search_ForAnArtifactsPath_FindsTheArtifact()
    {
        await using var t = await APageShownTwice();

        var r = await Find(t.W.Rosa, "reports");

        Assert.Equal(new[] { 1L }, ArtifactsFound(r));
    }

    [Fact]
    public async Task Search_FindingAnArtifact_SaysItsLatestVersion()
    {
        await using var t = await APageShownTwice();

        var a = Documents(await Find(t.W.Rosa, "tax APIs compared"))[0];

        Assert.Equal((t.Thread, 2), (a.GetProperty("threadId").GetInt64(), a.GetProperty("version").GetProperty("number").GetInt32()));
    }

    [Fact]
    public async Task Search_FindingAnArtifactWhoseLatestVersionIsRedacted_SaysTheVersionBefore()
    {
        await using var t = await APageShownTwice();
        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = 2 })).EnsureSuccessStatusCode();

        var a = Documents(await Find(t.W.Rosa, "tax APIs compared"))[0];

        Assert.Equal(1, a.GetProperty("version").GetProperty("number").GetInt32());
    }

    [Fact]
    public async Task Search_ForAnArtifactWithEveryVersionRedacted_FindsNothing()
    {
        await using var t = await APageShownTwice();

        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = (int?)null })).EnsureSuccessStatusCode();

        Assert.Empty(ArtifactsFound(await Find(t.W.Rosa, "tax APIs compared")));
    }

    [Fact]
    public async Task RedactArtifact_EveryVersion_TakesItsWordsOutOfTheIndex()
    {
        await using var t = await APageShownTwice();

        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = (int?)null })).EnsureSuccessStatusCode();
        await t.W.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();

        Assert.DoesNotContain("Tax APIs compared", IndexRows(t.W.App));
    }

    // ---- the index rebuilds to the same rows ----

    [Fact]
    public async Task RebuildSearchIndex_WithADocumentAndAnArtifactWithEveryVersionRedacted_MakesTheSameRows()
    {
        await using var t = await APageShownTwice();
        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = (int?)null })).EnsureSuccessStatusCode();
        var document = await OpenADocument(t.W.Rosa, t.Thread, "Pricing and packaging v3", PricingText);
        await NameAVersion(t.W.Rosa, document, "Ready for sign-off");
        await t.W.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        var before = IndexRows(t.W.App);

        (await t.W.Alex.Http.PostAsync("/api/admin/projections/search/rebuild", null)).EnsureSuccessStatusCode();

        Assert.Equal(before, IndexRows(t.W.App));
    }
}
