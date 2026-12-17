using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Documents from a repository (writing together, slice 2): a file on a branch opened through the company's connection with the
/// project's standing access; Check sources and Note outside change; bringing a change on the branch in; and Commit to branch (decision 12:
/// the branch it came from, or the thread's own branch with a pull request into a default or protected one; a request to a lead without
/// standing access).</summary>
public class DocumentSourceTests
{
    const string Split = "export function split(total: number) {\n  return [total / 2, total / 2]\n}\n";

    /// <summary>Checkout app on lumen-labs' GitHub (<see cref="AccessWorld"/>: Alex leads it, Rosa and Sam contribute), Rosa's thread in
    /// #checkout-app, and split.ts on rosa/split-payments.</summary>
    sealed record RosasBranch(AccessWorld A, ResearcherThread T) : IAsyncDisposable
    {
        public TestApp App => A.App;
        public FakeGitHub GitHub => A.GitHub;
        public Person Rosa => A.W.Rosa;
        public Person Alex => A.W.Alex;
        public DocumentSources Sources => App.Services.GetRequiredService<DocumentSources>();
        public SharedDocuments Docs => App.Services.GetRequiredService<SharedDocuments>();

        public static async Task<RosasBranch> WithSplitTs(string branch = "rosa/split-payments", bool protect = false)
        {
            var a = await AccessWorld.ResearcherWithLumenLabsOnGitHub();
            a.GitHub.Put("checkout-app", "main", "src/checkout/split.ts", Split);
            a.GitHub.Put("checkout-app", branch, "src/checkout/split.ts", Split, protect);
            return new(a, await a.ThreadStartedBy(w => w.Rosa, "@researcher help me with split payments"));
        }

        public Task<HttpResponseMessage> Open(string branch = "rosa/split-payments", string path = "src/checkout/split.ts", string repository = "lumen-labs/checkout-app") =>
            Rosa.Http.PostAsJsonAsync($"/api/threads/{T.Thread}/documents", new { input = new { source = new { kind = "repository", repository, branch, path } } });

        public async Task<long> Opened(string branch = "rosa/split-payments")
        {
            var r = await Open(branch);
            Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("canvasId").GetInt64();
        }

        public string Text(long doc) => DocumentText.Code(Docs.Open(doc).State);

        /// <summary>Rosa types <paramref name="text"/> at the end of the document, in her browser.</summary>
        public async Task RosaTypes(long doc, string text)
        {
            await using var hub = Rosa.Hub();
            await hub.StartAsync();
            var r = await hub.InvokeAsync<JsonElement>("OpenDocument", doc);
            using var editor = Editor.From(Convert.FromBase64String(r.GetProperty("state").GetString()!));
            await hub.InvokeAsync("Edit", doc, Convert.ToBase64String(editor.Type(text)));
        }

        public Task<HttpResponseMessage> Commit(Person who, long doc) => who.Http.PostAsync($"/api/canvases/{doc}/source/commit", null);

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

        public void ChangeSplitTsOnTheBranch() =>
            GitHub.Put("checkout-app", "rosa/split-payments", "src/checkout/split.ts", Split.Replace("total / 2, total / 2", "Math.ceil(total / 2), Math.floor(total / 2)"));

        public async ValueTask DisposeAsync() { await T.DisposeAsync(); await A.DisposeAsync(); }
    }

    // ---- opening ----

    [Fact]
    public async Task OpenADocument_FromARepositorysFile_StartsFromTheFileOnItsBranch()
    {
        await using var w = await RosasBranch.WithSplitTs();

        var doc = await w.Opened();

        Assert.Equal(Split, w.Text(doc));
    }

    [Fact]
    public async Task OpenADocument_FromARepositoryTheProjectDoesntHave_IsRefused()
    {
        await using var w = await RosasBranch.WithSplitTs();

        var r = await w.Open(repository: "lumen-labs/payments-api");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task OpenADocument_OfAFileThatIsntOnTheBranch_IsRefused()
    {
        await using var w = await RosasBranch.WithSplitTs();

        var r = await w.Open(path: "src/checkout/nothing.ts");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task OpenADocument_TheSameFileOnTheSameBranchAgain_IsTheSameDocument()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();

        var again = await w.Opened();

        Assert.Equal(doc, again);
    }

    // ---- Check sources ----

    [Fact]
    public async Task CheckSources_WhenTheFileChangedOnTheBranch_NotesItOnce()
    {
        await using var w = await RosasBranch.WithSplitTs();
        await w.Opened();
        w.GitHub.Put("checkout-app", "rosa/split-payments", "src/checkout/split.ts", Split.Replace("total / 2, total / 2", "Math.ceil(total / 2), Math.floor(total / 2)"));

        await w.Sources.CheckAll(); await w.Sources.CheckAll();

        Assert.Single(w.App.Events("SourceChanged"));
    }

    [Fact]
    public async Task CheckSources_WhenNothingChanged_NotesNothing()
    {
        await using var w = await RosasBranch.WithSplitTs();
        await w.Opened();

        await w.Sources.CheckAll();

        Assert.Empty(w.App.Events("SourceChanged"));
    }

    [Fact]
    public async Task CheckSources_OfADocumentInAnArchivedThread_NotesNothing()
    {
        await using var w = await RosasBranch.WithSplitTs();
        await w.Opened();
        await w.ArchiveTheThread();
        w.ChangeSplitTsOnTheBranch();

        await w.Sources.CheckAll();

        Assert.Empty(w.App.Events("SourceChanged"));
    }

    // ---- bringing a change in ----

    [Fact]
    public async Task BringIn_WhenTheThreadIsArchived_IsRefused_AndLeavesTheDocumentAsItEnded()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        w.ChangeSplitTsOnTheBranch();
        await w.Sources.CheckAll();
        await w.ArchiveTheThread();

        var r = await w.Rosa.Http.PostAsync($"/api/canvases/{doc}/source/bring-in", null);

        Assert.Equal((HttpStatusCode.Conflict, Split), (r.StatusCode, w.Text(doc)));
    }

    [Fact]
    public async Task Commit_WhenTheThreadIsArchived_IsRefused()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        await w.RosaTypes(doc, "// the cent goes first\n");
        await w.ArchiveTheThread();

        var r = await w.Commit(w.Rosa, doc);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task BringIn_MakesTheChangeOnTheBranchInTheDocument_KeepingWhatWasWrittenHere()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        await w.RosaTypes(doc, "// the cent goes first\n");
        w.GitHub.Put("checkout-app", "rosa/split-payments", "src/checkout/split.ts", Split.Replace("total / 2, total / 2", "Math.ceil(total / 2), Math.floor(total / 2)"));
        await w.Sources.CheckAll();

        (await w.Rosa.Http.PostAsync($"/api/canvases/{doc}/source/bring-in", null)).EnsureSuccessStatusCode();

        Assert.Equal("export function split(total: number) {\n  return [Math.ceil(total / 2), Math.floor(total / 2)]\n}\n// the cent goes first\n", w.Text(doc));
    }

    [Fact]
    public async Task Commit_WhileAChangeOnTheBranchIsntBroughtIn_IsRefused()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        w.GitHub.Put("checkout-app", "rosa/split-payments", "src/checkout/split.ts", Split + "// changed outside\n");
        await w.Sources.CheckAll();

        var r = await w.Commit(w.Rosa, doc);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    // ---- Commit to branch ----

    [Fact]
    public async Task Commit_ToTheBranchItCameFrom_CommitsTheDocumentThere()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        await w.RosaTypes(doc, "// the cent goes first\n");

        (await w.Commit(w.Rosa, doc)).EnsureSuccessStatusCode();

        var commit = Assert.Single(w.GitHub.Commits);
        Assert.Equal(("lumen-labs/checkout-app", "rosa/split-payments", Split + "// the cent goes first\n"), (commit.Repository, commit.Branch, commit.Text));
    }

    [Fact]
    public async Task Commit_NamesEveryoneWhoEditedItAsCoAuthors()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        await w.RosaTypes(doc, "// the cent goes first\n");

        (await w.Commit(w.Rosa, doc)).EnsureSuccessStatusCode();

        Assert.Contains("Co-authored-by: Rosa <rosa@users.cowork.invalid>", Assert.Single(w.GitHub.Commits).Message);
    }

    [Fact]
    public async Task Commit_ThenAnotherCheck_SeesNoChangeOnTheBranch()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        await w.RosaTypes(doc, "// the cent goes first\n");
        (await w.Commit(w.Rosa, doc)).EnsureSuccessStatusCode();

        await w.Sources.CheckAll();

        Assert.Empty(w.App.Events("SourceChanged"));
    }

    [Fact]
    public async Task Commit_FromTheDefaultBranch_CommitsToTheThreadsBranchAndOpensAPullRequestIntoIt()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened(branch: "main");
        await w.RosaTypes(doc, "// the cent goes first\n");

        var r = await w.Commit(w.Rosa, doc);

        r.EnsureSuccessStatusCode();
        Assert.Equal(($"cowork/{w.T.Thread}", "main"), (Assert.Single(w.GitHub.Commits).Branch, Assert.Single(w.GitHub.Pulls).Into));
    }

    [Fact]
    public async Task Commit_FromAProtectedBranch_OpensAPullRequestIntoIt()
    {
        await using var w = await RosasBranch.WithSplitTs(branch: "release", protect: true);
        var doc = await w.Opened(branch: "release");
        await w.RosaTypes(doc, "// the cent goes first\n");

        (await w.Commit(w.Rosa, doc)).EnsureSuccessStatusCode();

        Assert.Equal(($"cowork/{w.T.Thread}", "release"), (Assert.Single(w.GitHub.Pulls).Head, Assert.Single(w.GitHub.Pulls).Into));
    }

    [Fact]
    public async Task Commit_WhenTheBranchMovedMeanwhile_IsRefusedAndNotesTheChange()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        w.GitHub.Put("checkout-app", "rosa/split-payments", "src/checkout/split.ts", Split + "// pushed meanwhile\n");

        var r = await w.Commit(w.Rosa, doc);

        Assert.Equal((HttpStatusCode.Conflict, 1), (r.StatusCode, w.App.Events("SourceChanged").Count));
    }

    [Fact]
    public async Task Commit_WithoutStandingAccess_AsksALeadInstead()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        var folder = w.App.Sql().ExecuteScalar<long>("SELECT workspace_id FROM standing_access LIMIT 1");
        (await w.Alex.Http.DeleteAsync($"/api/projects/{w.A.W.ProjectId}/folders/{folder}")).EnsureSuccessStatusCode();

        var r = await w.Commit(w.Rosa, doc);

        Assert.Equal(("requested", 0), ((await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("outcome").GetString(), w.GitHub.Commits.Count));
    }

    [Fact]
    public async Task Commit_ByALead_WithoutStandingAccess_Commits()
    {
        await using var w = await RosasBranch.WithSplitTs();
        var doc = await w.Opened();
        var folder = w.App.Sql().ExecuteScalar<long>("SELECT workspace_id FROM standing_access LIMIT 1");
        (await w.Alex.Http.DeleteAsync($"/api/projects/{w.A.W.ProjectId}/folders/{folder}")).EnsureSuccessStatusCode();
        await w.Commit(w.Rosa, doc);

        (await w.Commit(w.Alex, doc)).EnsureSuccessStatusCode();

        Assert.Single(w.GitHub.Commits);
    }
}

/// <summary>Bringing in a change made outside, by lines (DocumentMerge).</summary>
public class DocumentMergeTests
{
    [Fact]
    public void Changes_ForAChangedLine_NameItWithTheLinesAroundIt()
    {
        var change = Assert.Single(DocumentMerge.Changes("a\nb\nc", "a\nB\nc"));

        Assert.Equal(new QuotedChange("b", "B", "a", "c"), change);
    }

    [Fact]
    public void Changes_ForAnAddedParagraph_AddItAfterTheOneBefore()
    {
        var text = DocumentMerge.Changes("# Spec\n\nOne.\n\nTwo.", "# Spec\n\nOne.\n\nNew.\n\nTwo.").Aggregate("# Spec\n\nOne.\n\nTwo.", (t, c) =>
        {
            var (at, why) = DocumentChanges.Locate(t, c);
            Assert.Null(why);
            return t[..at] + c.Replace + t[(at + c.Find.Length)..];
        });

        Assert.Equal("# Spec\n\nOne.\n\nNew.\n\nTwo.", text);
    }
}
