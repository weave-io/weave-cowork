using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A reply written under a document quotes it as it is now (0), or an earlier version of it: a named one or one its edits were grouped
/// into (Canvas history), by the canvas's stream version, which the quote never shows: it says the named version, or when that version was
/// made.</summary>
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
    public async Task Reply_QuotingAnEarlierVersionOfADocument_SaysWhenThatVersionWasMade()
    {
        await using var w = await TheDocumentAfterRosaTyped();

        var reply = await RosaQuotes(w, 2);

        reply.EnsureSuccessStatusCode();
        Assert.Equal(w.App.Events("DocumentEdited").Single().OccurredAt, (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("at").GetInt64());
    }

    [Fact]
    public async Task Reply_QuotingAVersionTheDocumentDoesntHave_IsRefused()
    {
        await using var w = await TheDocumentAfterRosaTyped();

        var reply = await RosaQuotes(w, 9);

        Assert.Equal(HttpStatusCode.BadRequest, reply.StatusCode);
    }

    [Fact]
    public async Task Reply_QuotingADocumentsNamedVersion_QuotesTheVersionItNames()
    {
        await using var w = await TheDocumentAfterRosaTyped();
        var named = await (await w.Rosa.Http.PostAsJsonAsync($"/api/canvases/{w.Document}/versions", new { name = "Ready for review" })).Content.ReadFromJsonAsync<JsonElement>();

        var reply = await RosaQuotes(w, named.GetProperty("version").GetInt32());

        reply.EnsureSuccessStatusCode();
        Assert.Equal(named.GetProperty("version").GetInt32(), (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote").GetProperty("version").GetInt32());
    }
}
