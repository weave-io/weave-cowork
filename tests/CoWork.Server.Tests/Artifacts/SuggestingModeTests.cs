using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A person's suggesting mode (writing together, slice 1's gaps): what they type becomes a suggestion, not a change; anyone else who sees
/// the thread accepts or rejects it, and its author may withdraw it.</summary>
public class SuggestingModeTests
{
    const string Spec = "# Split payments\n\n## Rounding\n\nThe cent goes on the first card.\n";

    /// <summary>Rosa's thread with Sam, and the spec opened in it as a document.</summary>
    static async Task<(SplitPaymentsSpec W, long Doc)> TheSpec()
    {
        var w = await SplitPaymentsSpec.OpenedByRosa();
        var doc = w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { format = "markdown", source = new { kind = "cowork" }, text = Spec }), "Split payments spec").CanvasId;
        return (w, doc);
    }

    static Task<HttpResponseMessage> Suggest(Person who, long doc, string find, string replace) =>
        who.Http.PostAsJsonAsync($"/api/canvases/{doc}/suggestions", new { find, replace });

    static string Text(SplitPaymentsSpec w, long doc) => DocumentText.Markdown(w.Docs.Open(doc).State);

    [Fact]
    public async Task Suggest_ByAPerson_RecordsTheirSuggestion_AndLeavesTheText()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;

        (await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the card with the larger share.")).EnsureSuccessStatusCode();

        var made = Assert.Single(w.App.Events("SuggestionMade"));
        Assert.Equal((w.Rosa.Id, true), (made.ActorId!.Value, Text(w, doc).Contains("The cent goes on the first card.")));
    }

    [Fact]
    public async Task Suggest_ByAPerson_WhenTheThreadIsArchived_IsRefused()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;
        w.ArchiveTheThread();

        var r = await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the card with the larger share.");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Suggest_OfTextThatIsntThere_IsRefused()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;

        var r = await Suggest(w.Rosa, doc, "The cent goes nowhere.", "x");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Suggest_ThatChangesNothing_IsRefused()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;

        var r = await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the first card.");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Accept_BySomeoneElse_MakesTheChange_AsTheAuthorsOnBehalfOfWhoAccepted()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;
        await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the card with the larger share.");

        (await w.Sam.Http.PostAsync($"/api/canvases/{doc}/suggestions/1/accept", null)).EnsureSuccessStatusCode();
        w.Docs.FlushAll();

        var edit = w.App.Events("DocumentEdited")[^1];
        Assert.Equal((true, w.Rosa.Id, w.Sam.Id), (Text(w, doc).Contains("the card with the larger share"), edit.ActorId!.Value, edit.OnBehalfOf!.Value));
    }

    [Fact]
    public async Task Accept_ByItsOwnAuthor_IsRefused()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;
        await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the card with the larger share.");

        var r = await w.Rosa.Http.PostAsync($"/api/canvases/{doc}/suggestions/1/accept", null);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Reject_ByItsOwnAuthor_WithdrawsIt()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;
        await Suggest(w.Rosa, doc, "The cent goes on the first card.", "The cent goes on the card with the larger share.");

        (await w.Rosa.Http.PostAsync($"/api/canvases/{doc}/suggestions/1/reject", null)).EnsureSuccessStatusCode();

        Assert.Single(w.App.Events("SuggestionRejected"));
    }

    [Fact]
    public async Task Suggest_ThatSpansParagraphs_ChangesThemOnceAccepted()
    {
        var (w, doc) = await TheSpec();
        await using var _ = w;
        await Suggest(w.Rosa, doc, "## Rounding\n\nThe cent goes on the first card.", "## Rounding\n\nShares are in the order's currency.\n\nThe cent goes on the larger share.");

        (await w.Sam.Http.PostAsync($"/api/canvases/{doc}/suggestions/1/accept", null)).EnsureSuccessStatusCode();

        Assert.Equal("# Split payments\n\n## Rounding\n\nShares are in the order's currency.\n\nThe cent goes on the larger share.", Text(w, doc).Trim());
    }
}
