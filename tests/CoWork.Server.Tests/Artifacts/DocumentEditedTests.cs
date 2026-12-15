using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>How a shared document's edits are recorded: one DocumentEdited per author, at most every couple of seconds while they type (an event per
/// key would be thousands), when they leave; and the Shared documents view, every recorded edit merged into one state, the snapshot it opens from.</summary>
public class DocumentEditedTests
{
    [Fact]
    public async Task FlushDue_AfterTwoSecondsOfTyping_RecordsOneDocumentEditedPerAuthor()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export "));
        await w.RosasBrowser.Edit(w.Document, rosas.Type("function "));
        await w.RosasBrowser.Edit(w.Document, rosas.Type("split() {}"));
        await w.SamsBrowser.Edit(w.Document, sams.Type("// Sam"));
        w.Clock.Pass(SharedDocuments.BatchEvery);

        w.Docs.FlushDue();

        await Wait.Until(() => w.Edits.Count == 2, "two DocumentEdited");
        Assert.Equal([(w.Rosa.Id, 3), (w.Sam.Id, 1)],
            w.Edits.Select(e => (e.ActorId!.Value, e.Data.GetProperty("updates").GetArrayLength())).OrderBy(x => x.Item2 == 1).ToList());
    }

    [Fact]
    public async Task FlushDue_BeforeTwoSecondsHavePassed_RecordsNothingYet()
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
        w.Clock.Pass(SharedDocuments.BatchEvery);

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
        w.Clock.Pass(SharedDocuments.BatchEvery);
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
        w.Clock.Pass(SharedDocuments.BatchEvery);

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

        var state = w.App.Sql().ExecuteScalar<byte[]>("SELECT state FROM canvas_documents WHERE canvas_id=@id", new { id = opened.CanvasId })!;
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
