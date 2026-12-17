using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Agents in documents (writing together, slice 1): cowork_doc_read, cowork_doc_edit and cowork_doc_suggest, the text named by a quote;
/// suggestions people accept or reject; and a person letting an agent write directly.</summary>
public class DocumentToolsTests
{
    const string Spec = "# Split payments\n\n## Who pays what\n\nThe buyer types the amount for the first card.\n\n## Rounding\n\nThe cent goes on the first card.\n";

    /// <summary>Rosa's thread with researcher (in its turn), and the spec Rosa opened in it as a document.</summary>
    sealed record SpecWithResearcher(ResearcherThread T, long Doc) : IAsyncDisposable
    {
        public TestApp App => T.W.App;
        public Person Rosa => T.W.Rosa;
        public long Researcher => T.W.ResearcherId;
        public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();
        public string Text => DocumentText.Markdown(Docs.Open(Doc).State).Trim();

        public static async Task<SpecWithResearcher> Open(string text = Spec, string format = "markdown")
        {
            var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher help me finish the split payments spec");
            var doc = t.W.App.Services.GetRequiredService<Canvases>().Open(t.Thread, new CanvasActor(t.W.Rosa.Id), DocumentCanvas.Id,
                JsonSerializer.SerializeToNode(new { format, source = new { kind = "cowork" }, text }), "Split payments spec").CanvasId;
            return new(t, doc);
        }

        public Task<(string Text, bool Error)> Tool(string name, object args) => McpCall.Tool(App, T.Token, name, args);
        public Task<(string Text, bool Error)> Suggest(string find, string replace, string? before = null) =>
            Tool(DocumentTools.SuggestTool, new { canvasId = Doc, find, replace, before });
        public Task<(string Text, bool Error)> Edit(string find, string replace) => Tool(DocumentTools.EditTool, new { canvasId = Doc, find, replace });
        public Task<HttpResponseMessage> LetResearcherWrite(bool allowed = true) =>
            Rosa.Http.PutAsJsonAsync($"/api/canvases/{Doc}/writers/{Researcher}", new { allowed });
        public Task<HttpResponseMessage> Accept(int number) => Rosa.Http.PostAsync($"/api/canvases/{Doc}/suggestions/{number}/accept", null);
        public Task<HttpResponseMessage> Reject(int number) => Rosa.Http.PostAsync($"/api/canvases/{Doc}/suggestions/{number}/reject", null);

        /// <summary>The researcher's turn ends, and CoWork archives Rosa's thread, as its timers do for a quiet one: from then on it's read only.</summary>
        public async Task ArchiveTheThread()
        {
            await T.Box.End();
            await Wait.Until(() => App.Events("TurnEnded").Count == 1, "the researcher's turn to end");
            App.Services.GetRequiredService<IEventStore>().Append(ctx =>
            {
                var batch = new Batch();
                Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, T.Thread, null, "quiet"));
                return batch.Events;
            });
        }

        /// <summary>What cowork_doc_edit and cowork_doc_suggest ask for, as the researcher, whatever its thread token's state (an archived thread's
        /// sandbox is stopped, and its token with it, on the server's own time).</summary>
        public Task<DocumentAgents.Outcome> ResearcherChanges(string find, string replace, bool suggest) =>
            App.Services.GetRequiredService<DocumentAgents>().Change(Doc, new CanvasActor(Researcher), new QuotedChange(find, replace, null, null), suggest);

        public ValueTask DisposeAsync() => T.DisposeAsync();
    }

    // ---- reading ----

    [Fact]
    public async Task DocRead_GivesTheTextAsMarkdown_MarkedAsTheDocumentsContent()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, error) = await w.Tool(DocumentTools.ReadTool, new { canvasId = w.Doc });

        Assert.False(error, text);
        Assert.Contains("<canvas-content canvas=\"" + w.Doc + "\" kind=\"document\">\n# Split payments\n\n## Who pays what", text);
    }

    [Fact]
    public async Task DocRead_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, _) = await w.Tool(DocumentTools.ReadTool, new { canvasId = w.Doc });

        Assert.EndsWith(Mcp.MentionHow, text);
    }

    [Fact]
    public async Task DocRead_SaysTheAgentSuggests_UntilAPersonLetsItWrite()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, _) = await w.Tool(DocumentTools.ReadTool, new { canvasId = w.Doc });

        Assert.Contains("You suggest changes in it", text);
    }

    // ---- suggesting ----

    [Fact]
    public async Task DocSuggest_RecordsASuggestion_AndLeavesTheTextAsItWas()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, error) = await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        Assert.False(error, text);
        Assert.Equal((1L, "The cent goes on the first card."), (Assert.Single(w.App.Events("SuggestionMade")).Long("number"), Assert.Single(w.App.Events("SuggestionMade")).Str("find")));
        Assert.Contains("The cent goes on the first card.", w.Text);
    }

    [Fact]
    public async Task DocEdit_WhereNoPersonLetTheAgentWrite_SuggestsInstead()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, _) = await w.Edit("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        Assert.Contains("since you may not write directly in this document", text);
        Assert.Single(w.App.Events("SuggestionMade"));
    }

    [Fact]
    public async Task DocSuggest_WithAQuoteThatIsntThere_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, error) = await w.Suggest("The cent goes nowhere.", "x");

        Assert.True(error);
        Assert.Contains("isn't in the document", text);
    }

    [Fact]
    public async Task DocSuggest_WithAQuoteThatsThereTwice_AsksForTheWordsAroundIt()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, error) = await w.Suggest("the first card", "the larger card");

        Assert.True(error);
        Assert.Contains("2 times", text);
    }

    [Fact]
    public async Task DocSuggest_WithTheWordsBeforeIt_FindsTheOnePlace()
    {
        await using var w = await SpecWithResearcher.Open();

        var (text, error) = await w.Suggest("the first card", "the larger card", before: "The cent goes on");

        Assert.False(error, text);
    }

    // ---- accepting and rejecting ----

    [Fact]
    public async Task AcceptSuggestion_MakesTheChange()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        (await w.Accept(1)).EnsureSuccessStatusCode();

        Assert.Contains("The cent goes on the card with the larger share.", w.Text);
    }

    [Fact]
    public async Task AcceptSuggestion_RecordsTheChangeAsTheAgents_OnBehalfOfWhoeverAccepted()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");
        (await w.Accept(1)).EnsureSuccessStatusCode();

        w.Docs.FlushAll();

        var edit = w.App.Events("DocumentEdited")[^1];
        Assert.Equal((w.Researcher, w.Rosa.Id), (edit.ActorId!.Value, edit.OnBehalfOf!.Value));
    }

    [Fact]
    public async Task AcceptSuggestion_WhoseTextChangedSince_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();
        await w.Edit("The cent goes on the first card.", "The cent is shared.");

        var r = await w.Accept(1);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task RejectSuggestion_ClosesIt_AndLeavesTheText()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        (await w.Reject(1)).EnsureSuccessStatusCode();

        var doc = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Doc}")).GetProperty("document");
        Assert.Equal((0, true), (doc.GetProperty("suggestions").GetArrayLength(), w.Text.Contains("The cent goes on the first card.")));
    }

    [Fact]
    public async Task TheCanvas_OfADocument_ListsItsOpenSuggestions()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.Suggest("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        var doc = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{w.Doc}")).GetProperty("document");

        var s = Assert.Single(doc.GetProperty("suggestions").EnumerateArray());
        Assert.Equal((w.Researcher, "The cent goes on the first card."), (s.GetProperty("by").GetInt64(), s.GetProperty("find").GetString()));
    }

    // ---- in an archived thread: read only ----

    [Fact]
    public async Task DocSuggest_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.ArchiveTheThread();

        var refused = await Assert.ThrowsAsync<CanvasRefusedException>(() => w.ResearcherChanges("The cent goes on the first card.", "The cent goes on the larger share.", suggest: true));

        Assert.Contains("read only: its thread is archived", refused.Message);
    }

    [Fact]
    public async Task DocEdit_WhereAPersonLetTheAgentWrite_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();
        await w.ArchiveTheThread();

        await Assert.ThrowsAsync<CanvasRefusedException>(() => w.ResearcherChanges("The cent goes on the first card.", "The cent goes on the larger share.", suggest: false));

        Assert.Contains("The cent goes on the first card.", w.Text);
    }

    [Fact]
    public async Task AcceptSuggestion_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();
        await w.ResearcherChanges("The cent goes on the first card.", "The cent goes on the larger share.", suggest: true);
        await w.ArchiveTheThread();

        var r = await w.Accept(1);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    // ---- writing directly ----

    [Fact]
    public async Task DocEdit_WhereAPersonLetTheAgentWrite_ChangesTheTextAtOnce()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();

        var (text, error) = await w.Edit("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        Assert.False(error, text);
        Assert.Contains("The cent goes on the card with the larger share.", w.Text);
    }

    [Fact]
    public async Task DocEdit_InAParagraph_KeepsTheRestOfTheDocumentAsItWas()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();

        await w.Edit("the first card.\n\n## Rounding", "the first card; the second takes the rest.\n\n## Rounding");

        Assert.Equal("# Split payments\n\n## Who pays what\n\nThe buyer types the amount for the first card; the second takes the rest.\n\n## Rounding\n\nThe cent goes on the first card.", w.Text);
    }

    [Fact]
    public async Task DocEdit_RecordsWhatTheAgentWroteAsItsOwn()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();
        await w.Edit("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        w.Docs.FlushAll();

        Assert.Contains(w.Researcher, w.App.Sql().Query<long>("SELECT member_id FROM document_authors WHERE canvas_id=@doc", new { doc = w.Doc }));
    }

    [Fact]
    public async Task DocEdit_InACodeDocument_ChangesTheCode()
    {
        await using var w = await SpecWithResearcher.Open("export const split = (total: number) => [total / 2, total / 2]\n", "code");
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();

        await w.Edit("[total / 2, total / 2]", "[Math.ceil(total / 2), Math.floor(total / 2)]");

        Assert.Equal("export const split = (total: number) => [Math.ceil(total / 2), Math.floor(total / 2)]\n",
            DocumentText.Code(w.Docs.Open(w.Doc).State));
    }

    [Fact]
    public async Task DocEdit_InACodeDocument_ShowsTheAgentsCaretOnTheLineItChanged()
    {
        await using var w = await SpecWithResearcher.Open("export const a = 1\nexport const split = (total: number) => [total / 2, total / 2]\n", "code");
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();

        await w.Edit("[total / 2, total / 2]", "[Math.ceil(total / 2), Math.floor(total / 2)]");

        var researcher = Assert.Single(w.App.Services.GetRequiredService<CanvasPresence>().In(w.T.Thread), e => e.MemberId == w.Researcher);
        Assert.Equal(("writing in line 2", JsonValueKind.Object), (researcher.Position!.Value.GetProperty("label").GetString(), researcher.Position.Value.GetProperty("cursor").GetProperty("head").ValueKind));
    }

    [Fact]
    public async Task DocEdit_ShowsTheAgentInTheDocument_WithItsCaret()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();

        await w.Edit("The cent goes on the first card.", "The cent goes on the card with the larger share.");

        var researcher = Assert.Single(w.App.Services.GetRequiredService<CanvasPresence>().In(w.T.Thread), e => e.MemberId == w.Researcher);
        Assert.Equal(("document:" + w.Doc, "writing in “Rounding”", JsonValueKind.Object),
            (researcher.Tab, researcher.Position!.Value.GetProperty("label").GetString(), researcher.Position.Value.GetProperty("cursor").GetProperty("head").ValueKind));
    }

    [Fact]
    public async Task LetWrite_ForAPerson_IsRefused()
    {
        await using var w = await SpecWithResearcher.Open();

        var r = await w.Rosa.Http.PutAsJsonAsync($"/api/canvases/{w.Doc}/writers/{w.T.W.Sam.Id}", new { allowed = true });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task LetWrite_TakenBack_MakesTheAgentSuggestAgain()
    {
        await using var w = await SpecWithResearcher.Open();
        (await w.LetResearcherWrite()).EnsureSuccessStatusCode();
        (await w.LetResearcherWrite(allowed: false)).EnsureSuccessStatusCode();

        var (text, _) = await w.Edit("The cent goes on the first card.", "The cent is shared.");

        Assert.Contains("Suggested it", text);
    }
}
