using System.Net.Http.Json;

namespace CoWork.Server.Tests.Library;

/// <summary>Only the librarian keeps a library (docs/build/library.md, slices 4 and 5): the commands are decided in Library against Project
/// libraries, and an agent that doesn't hold the role is refused, told who does (by name, never as @handle).</summary>
public class LibrarianOnlyTests
{
    const string Refusal = "Only the librarian keeps Checkout app's library: researcher holds the role there.";

    [Fact]
    public async Task FilingQueue_ReadByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var writer = await w.WritersThread();

        var (text, error) = await writer.Call("cowork_filing_queue", new { });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task FileCard_ByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var writer = await w.WritersThread();

        var (text, error) = await writer.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task ConfirmCard_ByTheAgentThatDraftedIt_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;

        var (text, error) = await writer.Call("cowork_confirm_card", new { card });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task SkipSource_ByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var writer = await w.WritersThread();

        var (text, error) = await writer.Call("cowork_skip_source", new { source = $"thread-{thread}", why = "Small talk." });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task AddTopic_ByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var writer = await w.WritersThread();

        var (text, error) = await writer.Call("cowork_topics", new { action = "add", topic = "Trials" });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task RenameTopic_ByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, drafted) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var writer = drafted;

        var (text, error) = await writer.Call("cowork_topics", new { action = "rename", topic = "Upgrades", to = "Upsell" });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task MergeTopics_ByAnAgentNotHoldingTheRole_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, drafted) = await w.WriterDrafts(new { topics = new[] { "Upgrades", "Upsell" }, facts = new[] { "The button says Move to Team." } });
        await using var writer = drafted;

        var (text, error) = await writer.Call("cowork_topics", new { action = "merge", topics = new[] { "Upsell" }, into = "Upgrades" });

        Assert.Equal((Refusal, true), (text, error));
    }

    [Fact]
    public async Task FileCard_WithTheLibraryOff_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();
        await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/library", new { on = false });

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.Equal(("Checkout app's library is off, so nothing new is filed.", true), (text, error));
    }
}
