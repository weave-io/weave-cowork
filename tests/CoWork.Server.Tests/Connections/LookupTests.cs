using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// A connection package over several MCP servers, with a lookup (decision 3, 15 December 2026): Google Docs, whose calls name a file and never
/// its shared drive. Its tools come from both its servers; a call that names a file is placed by asking Drive which shared drive it's in, as
/// the company, before the call goes out, and the answer is kept for the task; a file in no shared drive is account-wide. Its account is the
/// sign-in's own (the ID token), since neither server says whom CoWork acts as.
/// </summary>
public class LookupTests
{
    static async Task<(GoogleWorld W, ResearcherThread T)> RosasThread(params string[] resources)
    {
        var w = await GoogleWorld.ResearcherWithLumenLabsOnGoogle();
        foreach (var r in resources) await w.InTheProject(r);
        return (w, await w.ThreadStartedBy(x => x.Rosa));
    }

    [Fact]
    public async Task Connect_GoogleDocs_AddsAConnectionToTheAccountTheSignInNames()
    {
        await using var w = await GoogleWorld.ResearcherWithLumenLabsOnGoogle();

        var added = Assert.Single(w.App.Events("ConnectionAdded"));
        Assert.Equal((FakeGoogle.Email, FakeGoogle.Subject), (added.Str("account"), added.Str("externalId")));
    }

    [Fact]
    public async Task Dialog_WithGoogleDocsConnected_ReachesTheSharedDrivesDriveLists()
    {
        await using var w = await GoogleWorld.ResearcherWithLumenLabsOnGoogle();

        var row = (await w.W.Alex.Http.GetFromJsonAsync<JsonElement>("/api/connections")).GetProperty("connections").EnumerateArray().Single(c => c.GetProperty("kind").GetString() == "google-docs");

        Assert.True(row.GetProperty("error").ValueKind == JsonValueKind.Null, row.GetProperty("error").ToString());
        Assert.Equal((2, "shared drives"), (row.GetProperty("reaches").GetInt32(), row.GetProperty("noun").GetString()));
    }

    [Fact]
    public async Task ToolsList_ForAPackageOverTwoServers_HasBothServersTools()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        var names = (await w.Mcp(t, "tools/list")).GetProperty("tools").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();

        Assert.Equal((true, true), (names.Contains("read_doc"), names.Contains("get_file_metadata")));
    }

    [Fact]
    public async Task ToolsList_WithANameBothServersHave_TellsThemApartByServer()
    {
        await using var w = await GoogleWorld.ResearcherWithLumenLabsOnGoogle(shareAToolName: true);
        await w.InTheProject("drive-checkout");
        var t = await w.ThreadStartedBy(x => x.Rosa);

        var names = (await w.Mcp(t, "tools/list")).GetProperty("tools").EnumerateArray().Select(x => x.GetProperty("name").GetString()).ToList();

        Assert.Equal((true, true, false), (names.Contains("docs_search"), names.Contains("drive_search"), names.Contains("search")));
    }

    [Fact]
    public async Task Call_ToAToolUnderItsServersName_ReachesThatServer()
    {
        await using var w = await GoogleWorld.ResearcherWithLumenLabsOnGoogle(shareAToolName: true);
        await w.InTheProject("account-wide");
        var t = await w.ThreadStartedBy(x => x.Rosa);
        await w.Mcp(t, "tools/list");

        await w.CallTool(t, "drive_search", new { query = "refunds" });

        Assert.Equal(("drive", "search"), w.Google.Calls.Where(c => c.Tool == "search").Select(c => (c.Server, c.Tool)).Single());
    }

    [Fact]
    public async Task Call_ReadingADocInTheProjectsSharedDrive_LooksUpItsDriveThenReadsItWithoutAsking()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        Assert.Equal((false, true, 0), (error, text.Contains("The text of Refund rules."), w.App.Events("PermissionRequested").Count));
        Assert.Equal([("drive", "get_file_metadata"), ("docs", "read_doc")], w.Google.Calls.Where(c => c.Tool != "list_shared_drives").Select(c => (c.Server, c.Tool)).ToList());
    }

    [Fact]
    public async Task Call_ReadingADocInAnotherSharedDrive_AsksForThatDrive()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        await w.CallTool(t, "read_doc", new { documentId = "doc-payroll" });

        var requested = Assert.Single(w.App.Events("AccessRequested"));
        Assert.Equal(("drive-finance", "Finance", "read"), (requested.Str("resource"), requested.Str("name"), requested.Str("level")));
    }

    [Fact]
    public async Task Call_ReadingADocInNoSharedDrive_AsksForAccountWide()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        await w.CallTool(t, "read_doc", new { documentId = "doc-my-notes" });

        Assert.Equal("account-wide", Assert.Single(w.App.Events("AccessRequested")).Str("resource"));
    }

    [Fact]
    public async Task Call_ReadingTheSameDocTwiceInATask_LooksItUpOnce()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;
        await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        Assert.Single(w.Google.Calls, c => c.Tool == "get_file_metadata");
    }

    [Fact]
    public async Task Call_ChangingADocInTheProjectsSharedDrive_AsksBecauseItWrites()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        await w.CallTool(t, "update_doc", new { documentId = "doc-refund-rules", requests = new object[0] });

        var requested = Assert.Single(w.App.Events("AccessRequested"));
        Assert.Equal(("drive-checkout", "write"), (requested.Str("resource"), requested.Str("level")));
    }

    [Fact]
    public async Task Call_AboutAFileDriveDoesNotKnow_IsRefusedSayingCoWorkCouldNotPlaceIt()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "read_doc", new { documentId = "doc-nowhere" });

        Assert.True(error);
        Assert.StartsWith("CoWork couldn't tell which Google Docs shared drive doc-nowhere is in", text);
    }

    [Fact]
    public async Task Call_SearchingFiles_LeavesOutFilesInDrivesTheTaskCannotRead()
    {
        var (w, t) = await RosasThread("drive-checkout", "account-wide");
        await using var _ = w;

        var (text, _) = await w.CallTool(t, "search_files", new { query = "rules" });

        Assert.Equal((true, true, false), (text.Contains("Refund rules"), text.Contains("My notes"), text.Contains("Payroll")));
    }

    [Fact]
    public async Task Call_SearchingFilesWithoutAccountWide_AsksForItSinceTheSearchNamesNoDrive()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        await w.CallTool(t, "search_files", new { query = "rules" });

        Assert.Equal("account-wide", Assert.Single(w.App.Events("AccessRequested")).Str("resource"));
    }

    [Fact]
    public async Task Call_PlacedByALookup_RecordsWhatTheLookupSaidForTheThreadsRow()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;

        await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        var meta = JsonNode.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='tool'"))!;
        Assert.Equal(("get_file_metadata", "the Checkout shared drive"), ((string?)meta["lookups"]![0]!["tool"], (string?)meta["lookups"]![0]!["said"]));
    }

    [Fact]
    public async Task Call_ADocItLookedUpAlreadyInTheTask_RecordsNoLookup()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;
        await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        await w.CallTool(t, "read_doc", new { documentId = "doc-refund-rules" });

        var metas = w.App.Sql().Query<string>("SELECT meta FROM posts WHERE kind='tool' ORDER BY id").Select(m => JsonNode.Parse(m)!).ToList();
        Assert.Equal((true, false), (metas[0]["lookups"] is not null, metas[1]?.AsObject().ContainsKey("lookups") ?? true));
    }

    [Fact]
    public async Task Call_AfterAnAskForTheDocsDrive_SaysWhatTheLookupSaidOnTheRowOfTheCallThatWentOut()
    {
        var (w, t) = await RosasThread("drive-checkout");
        await using var _ = w;
        await w.CallTool(t, "read_doc", new { documentId = "doc-my-notes" });            // asks for account-wide: no row
        await w.InTheProject("account-wide");

        await w.CallTool(t, "read_doc", new { documentId = "doc-my-notes" });

        var meta = JsonNode.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='tool'"))!;
        Assert.Equal("it's in no shared drive, so it's account-wide", (string?)meta["lookups"]![0]!["said"]);
    }
}
