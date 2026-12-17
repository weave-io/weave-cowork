using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Edit document (writing together, shared state): a person's change to a shared document reaches everyone else who sees the thread at
/// once, and is accepted whatever the document's state; only who may not see it, a closed document and a canvas that isn't shared are refused.</summary>
public class EditDocumentTests
{
    [Fact]
    public async Task Edit_ByRosa_ReachesSamsBrowserAtOnce()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();

        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));

        var (canvas, by, update) = await w.SamsBrowser.NextHeard();
        sams.Receive(update);
        Assert.Equal((w.Document, w.Rosa.Id, "export function split() {}"), (canvas, by, sams.Text));
    }

    [Fact]
    public async Task Edit_ByRosa_IsNotSentBackToRosasOwnBrowser()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        sams.Receive((await w.SamsBrowser.NextHeard()).Update);

        await w.SamsBrowser.Edit(w.Document, sams.Type("\n// rounding: the first card takes the cent"));

        var (_, by, _) = await w.RosasBrowser.NextHeard();          // the first edit Rosa's browser hears is Sam's: never her own
        Assert.Equal(w.Sam.Id, by);
    }

    [Fact]
    public async Task Edit_BySomeoneWhoDoesntSeeTheThread_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var thread = (await w.Alex.Post(leads, "Budget for split payments")).GetProperty("id").GetInt64();
        await w.Alex.Post(leads, "40k", thread);
        var budget = w.Canvases.Open(thread, new CanvasActor(w.Alex.Id), DocumentCanvas.Id, JsonSerializer.SerializeToNode(new { format = "markdown" }), "Budget").CanvasId;
        using var rosas = Editor.Empty();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.Edit(budget, rosas.Type("Double it")));

        Assert.Contains($"There's no canvas {budget}", refused.Message);
    }

    [Fact]
    public async Task Edit_OfAClosedDocument_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        w.Canvases.Close(w.Document, new CanvasActor(w.Rosa.Id));
        using var sams = Editor.Empty();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(w.Document, sams.Type("too late")));

        Assert.Contains("is closed", refused.Message);
    }

    [Fact]
    public async Task Edit_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        w.ArchiveTheThread();
        using var sams = Editor.Empty();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(w.Document, sams.Type("too late")));

        Assert.Contains("read only: its thread is archived", refused.Message);
    }

    [Fact]
    public async Task Edit_WhenTheThreadIsArchived_LeavesTheDocumentAsItEnded()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty(); using var sams = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));
        w.ArchiveTheThread();

        await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(w.Document, sams.Type("// too late")));

        using var now = Editor.From((await w.RosasBrowser.Open(w.Document)).State);
        Assert.Equal("export function split() {}", now.Text);
    }

    [Fact]
    public async Task Edit_OfAPlan_IsRefusedAsItsStateIsntShared()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var plan = w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), "plan", JsonSerializer.SerializeToNode(new { name = "Rollout" })).CanvasId;
        using var sams = Editor.Empty();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(plan, sams.Type("step 1")));

        Assert.Contains("isn't a document", refused.Message);
    }

    [Fact]
    public async Task Edit_ThatIsntAYjsUpdate_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(w.Document, [1, 2, 3, 4, 5, 6, 7, 8]));

        Assert.Contains("isn't an edit of this document", refused.Message);
    }

    [Fact]
    public async Task Edit_BiggerThanAnEditMayBe_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var sams = Editor.Empty();

        var refused = await Assert.ThrowsAsync<HubException>(() => w.SamsBrowser.Edit(w.Document, sams.Type(new string('x', SharedDocuments.MaxUpdateBytes + 1))));

        Assert.Contains("One edit is at most 256 KB", refused.Message);
    }

    [Fact]
    public async Task ChangeState_OfADocument_IsRefusedAsItChangesByEdits()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var refused = Assert.Throws<CanvasRefusedException>(() => w.Canvases.ChangeState(w.Document, new CanvasActor(w.Rosa.Id),
            JsonSerializer.SerializeToNode(new[] { new { op = "add", path = "/text", value = "x" } }), 1));

        Assert.Contains("state is shared", refused.Message);
    }

    [Fact]
    public async Task OpenDocument_WithEditsNotRecordedYet_GivesThemToo()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        using var rosas = Editor.Empty();
        await w.RosasBrowser.Edit(w.Document, rosas.Type("export function split() {}"));

        var (state, _) = await w.SamsBrowser.Open(w.Document);

        using var sams = Editor.From(state);
        Assert.Equal("export function split() {}", sams.Text);
    }

    [Fact]
    public async Task OpenDocument_SaysTheMostOneEditMayBe_SoABrowserNeverSendsOneTheHubWouldDropTheConnectionOver()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();

        var opened = await w.SamsBrowser.Hub.InvokeAsync<JsonElement>("OpenDocument", w.Document);

        Assert.Equal(256 * 1024, opened.GetProperty("maxEditBytes").GetInt32());
    }

    [Fact]
    public async Task OpenDocument_OfOneInAThreadTheyDontSee_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var thread = (await w.Alex.Post(leads, "Budget for split payments")).GetProperty("id").GetInt64();
        await w.Alex.Post(leads, "40k", thread);
        var budget = w.Canvases.Open(thread, new CanvasActor(w.Alex.Id), DocumentCanvas.Id, JsonSerializer.SerializeToNode(new { format = "markdown", text = "The budget is 40k." })).CanvasId;

        var refused = await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.Open(budget));

        Assert.Contains($"There's no canvas {budget}", refused.Message);
    }
}
