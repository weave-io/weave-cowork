using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A reply written under a document quotes it as it is now, or one of its named versions: a document's versions are the ones someone
/// named ("v2 · Ready for review"), never its canvas's version, which moves with every recorded batch of edits.</summary>
public class DocumentQuoteTests
{
    static Task<HttpResponseMessage> RosaQuotes(SplitPaymentsSpec w, int version) =>
        w.Rosa.Http.PostAsJsonAsync($"/api/channels/{w.Channel}/posts", new { body = "the first card takes the cent", threadId = w.Thread, quote = new { canvasId = w.Document, version } });

    static async Task<SplitPaymentsSpec> TheDocumentAfterRosaTyped()
    {
        var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        w.Docs.FlushAll();                                      // its canvas moves to version 2
        return w;
    }

    [Fact]
    public async Task Reply_QuotingADocumentAsItIsNow_QuotesNoVersionOfIt()
    {
        await using var w = await TheDocumentAfterRosaTyped();

        var reply = await RosaQuotes(w, 0);

        reply.EnsureSuccessStatusCode();
        Assert.Equal(0, (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("version").GetInt32());
    }

    [Fact]
    public async Task Reply_QuotingADocumentsCanvasVersionThatNoOneNamed_IsRefused()
    {
        await using var w = await TheDocumentAfterRosaTyped();

        var reply = await RosaQuotes(w, 2);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }

    [Fact]
    public async Task Reply_QuotingADocumentsNamedVersion_QuotesThatVersion()
    {
        await using var w = await TheDocumentAfterRosaTyped();
        (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).EnsureSuccessStatusCode();

        var reply = await RosaQuotes(w, 1);

        reply.EnsureSuccessStatusCode();
        Assert.Equal(1, (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("version").GetInt32());
    }
}
