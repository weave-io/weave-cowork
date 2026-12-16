using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>How a shared document's edits are recorded: one DocumentEdited per author once they've been quiet for a couple of seconds, at most every
/// ten while they keep typing (an event per key would be thousands), when they leave, and at once for an edit no browser holds (an agent's); and
/// the Shared documents view, every recorded edit merged into one state, the snapshot it opens from.</summary>
public class DocumentEditedTests
{
    static readonly TimeSpan AKeyEvery = TimeSpan.FromSeconds(1);

    /// <summary>Rosa types a little every second (never quiet for 2) for <paramref name="howLong"/>, the server recording what's due after each;
    /// returns how many DocumentEdited it recorded.</summary>
    static async Task<int> RosaKeepsTyping(SplitPaymentsSpec w, Editor rosas, TimeSpan howLong)
    {
        var recorded = 0;
        for (var typing = TimeSpan.Zero; typing <= howLong; typing += AKeyEvery)
        {
            if (typing > TimeSpan.Zero) w.Clock.Pass(AKeyEvery);
            await w.RosasBrowser.Edit(w.Document, rosas.Type("x"));
            recorded += w.Docs.FlushDue();
        }
        return recorded;
    }

    [Fact]
    public async Task FlushDue_WhileSomeoneKeepsTypingForLessThanTenSeconds_RecordsNothingYet()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();

        var recorded = await RosaKeepsTyping(w, rosas, TimeSpan.FromSeconds(9));

        Assert.Equal((0, 0), (recorded, w.Edits.Count));
    }

    [Fact]
    public async Task FlushDue_WhenSomeoneHasKeptTypingForTenSeconds_RecordsWhatTheyTyped()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();

        var recorded = await RosaKeepsTyping(w, rosas, SharedDocuments.RecordAtLeastEvery);

        Assert.Equal((1, 1), (recorded, w.Edits.Count));
    }

    [Fact]
    public async Task Edit_ThatNoBrowserHolds_IsRecordedAtOnce()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var agents = Editor.Empty();

        await w.Docs.Edit(w.Document, new CanvasActor(w.Rosa.Id), agents.Type("export function split() {}"), fromConnection: null);

        Assert.Single(w.Edits);
    }

    [Fact]
    public async Task FlushDue_AfterTwoQuietSeconds_RecordsOneDocumentEditedPerAuthor()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export "));
        await w.RosasBrowser.Edit(w.Document, rosas.Type("function "));
        await w.RosasBrowser.Edit(w.Document, rosas.Type("split() {}"));
        await w.SamsBrowser.Edit(w.Document, sams.Type("// Sam"));
        w.Clock.Pass(SharedDocuments.QuietFor);

        w.Docs.FlushDue();

        await Wait.Until(() => w.Edits.Count == 2, "two DocumentEdited");
        Assert.Equal([(w.Rosa.Id, 3), (w.Sam.Id, 1)],
            w.Edits.Select(e => (e.ActorId!.Value, e.Data.GetProperty("updates").GetArrayLength())).OrderBy(x => x.Item2 == 1).ToList());
    }

    [Fact]
    public async Task FlushDue_WithinTwoSecondsOfTheirLastEdit_RecordsNothingYet()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));

        var recorded = w.Docs.FlushDue();

        Assert.Equal((0, 0), (recorded, w.Edits.Count));
    }

    [Fact]
    public async Task Edit_BySomeoneWhoLeaves_IsRecordedWhenTheyLeave()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));

        await w.RosasBrowser.Hub.StopAsync();

        await Wait.Until(() => w.Edits.Count == 1, "Rosa's DocumentEdited");
        Assert.Equal(w.Rosa.Id, w.Edits[0].ActorId);
    }

    [Fact]
    public async Task DocumentEdited_FromTwoPeople_MakesTheDocumentBothTyped()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        sams.Receive((await w.SamsBrowser.NextHeard()).Update);
        await w.SamsBrowser.Edit(w.Document, sams.Type("\n// the first card takes the cent"));
        w.Clock.Pass(SharedDocuments.QuietFor);

        w.Docs.FlushDue();

        await Wait.Until(() => w.Edits.Count == 2, "two DocumentEdited");
        Assert.Equal("export function split() {}\n// the first card takes the cent", w.RecordedText());
    }

    [Fact]
    public async Task RebuildProjections_AfterEdits_GivesTheSameDocument()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        w.Clock.Pass(SharedDocuments.QuietFor);
        w.Docs.FlushDue();
        await Wait.Until(() => w.Edits.Count == 1, "Rosa's DocumentEdited");

        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal("export function split() {}", w.RecordedText());
    }

    [Fact]
    public async Task DocumentEdited_MovesTheDocumentToItsStreamsVersion()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        w.Clock.Pass(SharedDocuments.QuietFor);

        w.Docs.FlushDue();

        await Wait.Until(() => w.Edits.Count == 1, "Rosa's DocumentEdited");
        Assert.Equal(2, w.App.Sql().ExecuteScalar<int>("SELECT version FROM canvases WHERE id=@id", new { id = w.Document }));
    }

    [Fact]
    public async Task Open_ADocumentWithText_RecordsTheTextAsItsFirstEdit()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var spec = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "documents", "split-payments.md"));

        var opened = w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { format = "markdown", source = new { kind = "cowork" }, text = spec }), "Split payments spec");

        using var c = w.App.Sql();
        var state = SharedDocuments.State(c, opened.CanvasId);
        Assert.Equal(DocumentText.ToMarkdown(DocumentText.ParseMarkdown(spec)), DocumentText.Markdown(state));
    }

    [Fact]
    public async Task Open_ADocumentFromAnArtifactThisThreadHasnt_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var refused = Assert.Throws<CanvasRefusedException>(() => w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { source = new { kind = "artifact", artifact = 7 } })));

        Assert.Equal("There's no artifact 7 in this thread.", refused.Message);
    }
}
