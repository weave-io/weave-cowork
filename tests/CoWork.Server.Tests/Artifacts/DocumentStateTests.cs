using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The Shared documents view, as y-leveldb and Automerge keep a document: a snapshot (<c>canvas_documents</c>) and a tail of the updates
/// recorded since (<c>document_updates</c>). A DocumentEdited appends its updates to the tail, so recording a batch costs its own size, not the
/// document's; the tail is folded into the snapshot only once it holds more than <see cref="SharedDocuments.FoldAfter"/> updates or outgrows the
/// snapshot. Everything that reads a document's state reads both.</summary>
public class DocumentStateTests
{
    /// <summary>A code document of about 100 KB, opened by Rosa in her thread: its text is its first edit, folded into its snapshot.</summary>
    static long ALargeDocument(SplitPaymentsSpec w) =>
        w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id,
            JsonSerializer.SerializeToNode(new { format = "code", language = "ts", source = new { kind = "cowork" }, text = string.Concat(Enumerable.Repeat("export const fee = 0.029 // per card\n", 2800)) }),
            "fees.ts").CanvasId;

    static byte[] Snapshot(SplitPaymentsSpec w, long canvas) =>
        w.App.Sql().ExecuteScalar<byte[]>("SELECT state FROM canvas_documents WHERE canvas_id=@canvas", new { canvas })!;

    static int Tail(SplitPaymentsSpec w, long canvas) =>
        w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM document_updates WHERE canvas_id=@canvas", new { canvas });

    /// <summary>Rosa's browser types <paramref name="text"/> at the end of the document, and her batch is recorded.</summary>
    static async Task RosaTypesAndItsRecorded(SplitPaymentsSpec w, long canvas, string text)
    {
        using var rosas = Editor.From(w.Docs.Open(canvas).State);
        await w.RosasBrowser.Edit(canvas, rosas.Type(text));
        w.Clock.Pass(SharedDocuments.QuietFor);
        w.Docs.FlushDue();
    }

    [Fact]
    public async Task DocumentEdited_InALargeDocument_LeavesItsSnapshotAsItWas()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        var snapshot = Snapshot(w, fees);

        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");

        Assert.Equal(snapshot, Snapshot(w, fees));
    }

    [Fact]
    public async Task DocumentEdited_InALargeDocument_AppendsItsUpdateToTheTail()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);

        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");

        Assert.Equal(1, Tail(w, fees));
    }

    [Fact]
    public async Task Open_ADocumentWithEditsInItsTail_GivesTheWholeDocument()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");
        w.Clock.Pass(SharedDocuments.KeepIdle);
        w.Docs.FlushDue();                                      // it leaves memory: opening it reads what's stored

        var (state, _) = await w.SamsBrowser.Open(fees);

        Assert.EndsWith("// per card\n// refunds go back to each card", DocumentText.Code(state));
    }

    [Fact]
    public async Task State_OfADocumentWithEditsInItsTail_IsTheSnapshotAndTheTailMerged()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");

        using var c = w.App.Sql();
        var state = SharedDocuments.State(c, fees);

        Assert.EndsWith("// per card\n// refunds go back to each card", DocumentText.Code(state));
    }

    [Fact]
    public async Task DocumentEdited_WhenTheTailOutgrowsTheSnapshot_FoldsItIn()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        await RosaTypesAndItsRecorded(w, w.Document, "export function split() {}");      // an empty document: any edit outgrows it

        Assert.Equal((0, "export function split() {}"), (Tail(w, w.Document), DocumentText.Code(Snapshot(w, w.Document))));
    }

    [Fact]
    public async Task DocumentEdited_WhenTheTailHoldsMoreThanFoldAfterUpdates_FoldsItIn()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        using var rosas = Editor.From(w.Docs.Open(fees).State);
        var keys = Enumerable.Range(0, SharedDocuments.FoldAfter + 1).Select(_ => rosas.Type("x")).ToList();
        foreach (var key in keys) await w.Docs.Edit(fees, new CanvasActor(w.Rosa.Id), key, "rosas-browser");
        w.Clock.Pass(SharedDocuments.QuietFor);

        w.Docs.FlushDue();

        Assert.Equal((0, rosas.Text), (Tail(w, fees), DocumentText.Code(Snapshot(w, fees))));
    }

    [Fact]
    public async Task RebuildProjections_WithEditsInTheTail_GivesTheSameDocument()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");

        w.App.Services.GetRequiredService<IEventStore>().RebuildProjections();

        using var c = w.App.Sql();
        Assert.EndsWith("// per card\n// refunds go back to each card", DocumentText.Code(SharedDocuments.State(c, fees)));
    }

    // ---- a document's state at a version of its stream ----

    static int VersionOf(SplitPaymentsSpec w, long canvas) =>
        w.App.Sql().ExecuteScalar<int>("SELECT version FROM canvases WHERE id=@canvas", new { canvas });

    [Fact]
    public async Task StateAt_AVersionInTheTail_HasTheEditsUpToItAndNoneAfter()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        await RosaTypesAndItsRecorded(w, fees, "// refunds");
        var refunds = VersionOf(w, fees);
        await RosaTypesAndItsRecorded(w, fees, " go back to each card");

        var state = w.Docs.StateAt(fees, refunds);

        Assert.EndsWith("// per card\n// refunds", DocumentText.Code(state));
    }

    [Fact]
    public async Task StateAt_AVersionFoldedIntoTheSnapshot_ReplaysItsEditsUpToIt()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        await RosaTypesAndItsRecorded(w, w.Document, "export function split() {}");       // a small document: each edit is folded in at once
        var split = VersionOf(w, w.Document);
        await RosaTypesAndItsRecorded(w, w.Document, "\n// the first card takes the cent: when a total doesn't split evenly, the card with the larger share pays the odd cent, so the two charges always add up to the order's total");   // bigger than the snapshot: folded in too

        var state = w.Docs.StateAt(w.Document, split);

        Assert.Equal("export function split() {}", DocumentText.Code(state));
    }

    [Fact]
    public async Task StateAt_ItsLatestVersion_IsWhatsRecorded()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var fees = ALargeDocument(w);
        await RosaTypesAndItsRecorded(w, fees, "// refunds go back to each card");

        var state = w.Docs.StateAt(fees, VersionOf(w, fees));

        using var c = w.App.Sql();
        Assert.Equal(DocumentText.Code(SharedDocuments.State(c, fees)), DocumentText.Code(state));
    }
}
