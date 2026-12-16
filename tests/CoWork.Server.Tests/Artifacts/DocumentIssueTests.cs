using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Documents from a tool (writing together, slice 3): an issue's description opened through the company's connection with the
/// project's standing access, its fields the tool's; a change made in the tool noted and brought in before saving; Save to Linear (or GitHub)
/// as CoWork, with a comment naming who edited it; a request to a lead without write access. And a page read only here (decision 8).</summary>
public class DocumentIssueTests
{
    /// <summary>Checkout app with Linear's Checkout team (<see cref="ToolsWorld"/>: Alex leads it, Rosa and Sam contribute), and Rosa's thread.</summary>
    sealed record LinearIssue(ToolsWorld W, ResearcherThread T) : IAsyncDisposable
    {
        public TestApp App => W.App;
        public Person Rosa => W.W.Rosa;
        public Person Alex => W.W.Alex;
        public DocumentSources Sources => App.Services.GetRequiredService<DocumentSources>();
        public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();

        public static async Task<LinearIssue> CheckoutTeam(bool writes = true)
        {
            var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
            await w.CheckoutTeamInTheProject(writes);
            return new(w, await w.ThreadStartedBy(x => x.Rosa, "@researcher let's tighten LUM-142"));
        }

        public Task<HttpResponseMessage> Open(string id = "LUM-142", string service = "linear") =>
            Rosa.Http.PostAsJsonAsync($"/api/threads/{T.Thread}/documents", new { input = new { source = new { kind = "issue", service, id } } });

        public async Task<long> Opened(string id = "LUM-142")
        {
            var r = await Open(id);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        }

        public string Text(long doc) => DocumentText.Markdown(Docs.Open(doc).State);

        public Task<HttpResponseMessage> Save(Person who, long doc) => who.Http.PostAsync($"/api/canvases/{doc}/source/commit", null);

        /// <summary>Rosa adds a line at the end of the description, in her browser.</summary>
        public async Task RosaAdds(long doc, string line)
        {
            var made = DocumentChanges.Apply(Docs.Open(doc).State, "markdown", new QuotedChange("- Each line rounds on its own.", "- Each line rounds on its own.\n" + line));
            await using var hub = Rosa.Hub();
            await hub.StartAsync();
            await hub.InvokeAsync("Edit", doc, Convert.ToBase64String(made.Update));
        }

        public async ValueTask DisposeAsync() { await T.DisposeAsync(); await W.DisposeAsync(); }
    }

    [Fact]
    public async Task OpenADocument_FromALinearIssue_StartsFromItsDescription()
    {
        await using var w = await LinearIssue.CheckoutTeam();

        var doc = await w.Opened();

        Assert.Contains("A refund of three lines rounds once", w.Text(doc));
    }

    [Fact]
    public async Task TheCanvas_OfAnIssue_ShowsItsFieldsAsTheTools()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        var doc = await w.Opened();

        var source = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{doc}")).GetProperty("document").GetProperty("source");

        Assert.Contains(source.GetProperty("fields").EnumerateArray(), f => f.GetProperty("label").GetString() == "State" && f.GetProperty("value").GetString() == "In Progress");
    }

    [Fact]
    public async Task OpenADocument_FromAnIssueInATeamTheProjectDoesntHave_IsRefused()
    {
        await using var w = await LinearIssue.CheckoutTeam();

        var r = await w.Open("PAY-7");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task CheckSources_WhenTheIssueWasEditedInLinear_NotesItOnce()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        await w.Opened();
        w.W.Linear.EditInLinear("LUM-142", w.W.Linear.Descriptions["LUM-142"].Description + "\n- Receipts show each share.");

        await w.Sources.CheckAll(); await w.Sources.CheckAll();

        Assert.Single(w.App.Events("SourceChanged"));
    }

    [Fact]
    public async Task Save_WhileAChangeInLinearIsntBroughtIn_IsRefused()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        var doc = await w.Opened();
        w.W.Linear.EditInLinear("LUM-142", "Rewritten in Linear.");
        await w.Sources.CheckAll();

        var r = await w.Save(w.Rosa, doc);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task BringIn_ThenSave_KeepsTheChangeMadeInLinearAndTheOneMadeHere()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        var doc = await w.Opened();
        await w.RosaAdds(doc, "- Partial refunds of one line touch one card.");
        w.W.Linear.EditInLinear("LUM-142", w.W.Linear.Descriptions["LUM-142"].Description.Replace("drifts by a cent", "drifts by a cent or two"));
        await w.Sources.CheckAll();
        (await w.Rosa.Http.PostAsync($"/api/canvases/{doc}/source/bring-in", null)).EnsureSuccessStatusCode();

        (await w.Save(w.Rosa, doc)).EnsureSuccessStatusCode();

        var saved = w.W.Linear.Descriptions["LUM-142"].Description;
        Assert.True(saved.Contains("a cent or two") && saved.Contains("Partial refunds of one line"), saved);
    }

    [Fact]
    public async Task Save_SavesTheDescriptionToLinear_AsCoWork()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        var doc = await w.Opened();
        await w.RosaAdds(doc, "- Partial refunds of one line touch one card.");

        (await w.Save(w.Rosa, doc)).EnsureSuccessStatusCode();

        Assert.Contains("- Partial refunds of one line touch one card.", w.W.Linear.Descriptions["LUM-142"].Description);
    }

    [Fact]
    public async Task Save_LeavesACommentNamingWhoEditedIt()
    {
        await using var w = await LinearIssue.CheckoutTeam();
        var doc = await w.Opened();
        await w.RosaAdds(doc, "- Partial refunds of one line touch one card.");

        (await w.Save(w.Rosa, doc)).EnsureSuccessStatusCode();

        Assert.Equal("Edited in CoWork by Rosa.", Assert.Single(w.W.Linear.Comments["LUM-142"]));
    }

    [Fact]
    public async Task Save_WithoutWriteAccessToTheTeam_AsksALead()
    {
        await using var w = await LinearIssue.CheckoutTeam(writes: false);
        var doc = await w.Opened();

        var r = await w.Save(w.Rosa, doc);

        Assert.Equal("requested", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString());
    }

    // ---- GitHub issues ----

    [Fact]
    public async Task OpenADocument_FromAGitHubIssue_StartsFromItsBody_AndSavesItBack()
    {
        await using var a = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
        var t = await a.ThreadStartedBy(w => w.Rosa, "@researcher split payments");
        var r = await a.W.Rosa.Http.PostAsJsonAsync($"/api/threads/{t.Thread}/documents", new { input = new { source = new { kind = "issue", service = "github", id = "lumen-labs/checkout-app#88" } } });
        r.EnsureSuccessStatusCode();
        var doc = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();

        (await a.W.Rosa.Http.PostAsync($"/api/canvases/{doc}/source/commit", null)).EnsureSuccessStatusCode();

        Assert.Equal(("When an order splits, one cent can go missing.", "lumen-labs/checkout-app#88"),
            (a.GitHub.Issues["lumen-labs/checkout-app#88"].Body.Split('\n')[0], Assert.Single(a.GitHub.IssueComments).Issue));
        await t.DisposeAsync();
    }

    // ---- a page read only here (decision 8) ----

    [Fact]
    public async Task Edit_OfAPageReadOnlyHere_IsRefused()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var page = w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id, JsonSerializer.SerializeToNode(new
        {
            format = "markdown", text = "# Refund policy\n\nRefunds go back to the card.",
            source = new { kind = "page", service = "wiki", id = "refund-policy", connection = 1, resource = "account-wide", revision = "r1", readOnly = true },
        }), "Refund policy").CanvasId;
        var (state, _) = await w.RosasBrowser.Open(page);
        using var rosa = Editor.From(state);

        await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.Edit(page, rosa.Type("x")));
    }

    [Fact]
    public async Task TheCanvas_OfAPageReadOnlyHere_CantBeWritten()
    {
        await using var w = await SplitPaymentsSpec.OpenedByRosa();
        var page = w.Canvases.Open(w.Thread, new CanvasActor(w.Rosa.Id), DocumentCanvas.Id, JsonSerializer.SerializeToNode(new
        {
            format = "markdown", text = "# Refund policy",
            source = new { kind = "page", service = "wiki", id = "refund-policy", connection = 1, resource = "account-wide", revision = "r1", readOnly = true },
        }), "Refund policy").CanvasId;

        var can = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{page}")).GetProperty("can").GetProperty("write").GetBoolean();

        Assert.False(can);
    }
}
