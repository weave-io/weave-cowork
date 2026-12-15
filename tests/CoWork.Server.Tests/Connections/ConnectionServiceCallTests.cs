using System.Text.Json;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// The tool gateway in front of a connection service (connection packages, slice 2): a sandbox's harness sees the tools the package declares,
/// and each call is checked against the task's access to the book it touches (named by an argument, or placed by the service) before the
/// service carries it out with its own credential. A tool declared with <c>asks</c> asks even where agents may write. What the service
/// answers is filtered by book; a service that isn't connected fails the call with a sentence.
/// </summary>
public class ConnectionServiceCallTests
{
    static async Task<(LedgerWorld W, ResearcherThread T)> RosasThread(bool writes = false)
    {
        var w = await LedgerWorld.ResearcherWithLumenLabsOnLedger();
        await w.EuBookInTheProject(writes);
        return (w, await w.ThreadStartedBy(x => x.Rosa));
    }

    [Fact]
    public async Task ToolsList_ForALedgerConnection_IsWhatItsPackageDeclares()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var tools = (await w.Mcp(t, "tools/list")).GetProperty("tools").EnumerateArray()
            .Select(x => (x.GetProperty("name").GetString(), x.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean())).ToList();

        Assert.Equal([("find_invoices", true), ("get_invoice", true), ("issue_credit_note", false), ("add_note", false)], tools);
    }

    [Fact]
    public async Task Call_FindingInvoicesInTheProjectsBook_ReachesTheServiceWithoutAsking()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (_, error) = await w.CallTool(t, "find_invoices", new { book = "EU" });

        Assert.Equal((false, 0, "find_invoices"), (error, w.App.Events("PermissionRequested").Count, Assert.Single(w.Service.Calls).Tool));
    }

    [Fact]
    public async Task Call_FindingInvoices_LeavesOutTheItemsInABookTheTaskCannotRead()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, _) = await w.CallTool(t, "find_invoices", new { book = "EU" });

        Assert.Equal((true, false, true), (text.Contains("INV-2041"), text.Contains("INV-3102"), text.Contains("CoWork left out 1 item")));
    }

    [Fact]
    public async Task Call_ReadingAnInvoiceTheServicePlacesInAnotherBook_AsksForThatBook()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        await w.CallTool(t, "get_invoice", new { invoice = "INV-3102" });

        var requested = Assert.Single(w.App.Events("AccessRequested"));
        Assert.Equal(("us", "read"), (requested.Str("resource"), requested.Str("level")));
    }

    [Fact]
    public async Task Call_ToAToolThatAlwaysAsks_AsksEvenWhereAgentsMayWrite()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "issue_credit_note", new { invoice = "INV-2041", amount = 1.84, reason = "Refund rounding, LUM-142" });

        var ask = Assert.Single(w.App.Events("PermissionRequested"));
        Assert.Equal(("researcher wants to issue a credit note for INV-2041 in Ledger", w.W.Rosa.Id), (ask.Str("title"), ask.Long("ownerId")));
    }

    [Fact]
    public async Task Call_ToAToolThatAlwaysAsks_SendsNothingToTheServiceBeforeTheAnswer()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "issue_credit_note", new { invoice = "INV-2041", amount = 1.84, reason = "Refund rounding, LUM-142" });

        Assert.Empty(w.Service.Calls);
    }

    [Fact]
    public async Task Ask_ForAToolThatAlwaysAsks_CannotBeAllowedForTheProject()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "issue_credit_note", new { invoice = "INV-2041", amount = 1.84, reason = "Refund rounding, LUM-142" });

        var ask = Assert.Single(w.App.Events("PermissionRequested"));
        Assert.Equal(["task", "deny"], ask.Data.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetString()).ToList());
    }

    [Fact]
    public async Task Call_AWriteThatWentThrough_ReachesTheServiceSayingWhoAsked()
    {
        var (w, t) = await RosasThread(writes: true);
        await using var _ = w;

        await w.CallTool(t, "add_note", new { invoice = "INV-2041", text = "Credit note due." });

        var call = Assert.Single(w.Service.Calls);
        Assert.Equal(("Credit note due.\n\nAsked by Rosa in #checkout-app · done by researcher", "Rosa"),
            (call.Arguments.GetProperty("text").GetString(), call.OnBehalfOf?.Name));
    }

    [Fact]
    public async Task Call_ToAToolThePackageDoesNotDeclare_IsRefused()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "delete_book", new { book = "EU" });

        Assert.Equal((true, true, 0), (error, text.StartsWith("Ledger has no tool delete_book"), w.Service.Calls.Count));
    }

    [Fact]
    public async Task Call_WhileTheServiceIsNotConnected_FailsSayingSo()
    {
        var (w, t) = await RosasThread();
        await using var _ = w;
        await w.Service.DisposeAsync();
        await Wait.Until(() => w.App.Events("ConnectionServiceDisconnected").Count == 1, "ledger-service to drop");

        var (text, error) = await w.CallTool(t, "find_invoices", new { book = "EU" });

        Assert.True(error);
        Assert.StartsWith("ledger-service isn't connected", text);
    }
}
