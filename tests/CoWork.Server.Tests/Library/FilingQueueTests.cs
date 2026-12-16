using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>The filing queue (docs/build/library.md, slices 4 and 5): the finished sources nobody filed yet in a project whose library is on, and
/// the drafts to confirm; the librarian reads it within its boundary, and people see a line only when they see its source.</summary>
public class FilingQueueTests
{
    [Fact]
    public async Task FilingQueue_AThreadPeopleArchivedWithoutResolvingIt_WaitsToBeFiled()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();

        var thread = await w.PeopleSettle();

        Assert.Equal([$"thread-{thread}"], w.Waiting());
    }

    [Fact]
    public async Task FilingQueue_WithTheLibraryOff_TakesNothing()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await w.PeopleSettle();

        Assert.Empty(w.Waiting());
    }

    [Fact]
    public async Task FilingQueue_ADraftAnAgentMade_WaitsToBeConfirmedInsteadOfItsThread()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();

        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;

        Assert.Equal([card], w.Waiting());
    }

    [Fact]
    public async Task FilingQueueTool_ListsADraftToConfirmWithItsFacts()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy(), title: "Upgrade screen copy");
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        var (queue, error) = await librarian.Call("cowork_filing_queue", new { });

        Assert.False(error);
        Assert.Matches($"- {card}: a card writer drafted of thread-{writer.Thread}, “Upgrade screen copy” in #checkout-app, resolved by writer on .+\\. To confirm \\(cowork_confirm_card\\)\\.\n"
            + "  Topics: Upgrades\\.\n  - fact-[0-9a-f]{10} \\(from 2026-12-14\\): The upgrade button says \"Move to Team\"\\.", queue);
    }

    [Fact]
    public async Task FilingQueueTool_EndsWithTheFactsInForceAndTheirIds()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var card = await librarian.FilesTheOldPrice(launch);
        await w.PeopleSettle(title: "Packaging v3 sign-off");

        var (queue, _) = await librarian.Call("cowork_filing_queue", new { });

        Assert.EndsWith($"- {w.FactsOf(card)[0]} [Pricing and packaging] (holds from 2026-06-14): Team plan is €10 a seat a month. (from “Packaging for launch: Team goes to €12 a seat a month from 1 February.”, {card})\n{Mcp.MentionHow}", queue);
    }

    [Fact]
    public async Task FilingQueueTool_LeavesOutSourcesInChannelsTheLibrarianIsntIn()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(channel: await w.PrivateLeadsWithRosa());
        await using var librarian = await w.TheLibrarianAtWork();

        var (queue, _) = await librarian.Call("cowork_filing_queue", new { });

        Assert.Equal("Nothing waits in Checkout app's filing queue that you may see.", queue);
    }

    [Fact]
    public async Task FilingQueueTool_LeavesOutSourcesInAPrivateChannelSomeoneWhoReadsTheThreadDoesntSee()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(channel: await w.PrivateLeadsWithTheResearcher());
        await using var librarian = await w.TheLibrarianAtWork();

        var (queue, _) = await librarian.Call("cowork_filing_queue", new { });

        Assert.Equal("Nothing waits in Checkout app's filing queue that you may see.", queue);
    }

    [Fact]
    public async Task FilingTab_ShowsAWaitingSourceToSomeoneWhoSeesItsChannel()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle(channel: await w.PrivateLeadsWithRosa());

        var tab = await w.Rosa.FilingTab(w.ProjectId);

        Assert.Equal([$"thread-{thread}"], tab.GetProperty("waiting").EnumerateArray().Select(q => q.GetProperty("source").GetString()));
    }

    [Fact]
    public async Task FilingTab_LeavesOutAWaitingSourceFromAChannelSomeoneDoesntSee()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(channel: await w.PrivateLeadsWithRosa());

        var tab = await w.Sam.FilingTab(w.ProjectId);

        Assert.Equal(0, tab.GetProperty("waiting").GetArrayLength());
    }

    [Fact]
    public async Task FilingQueue_ACardWithdrawnBecauseAPostWasRedacted_PutsItsThreadBackToBeFiledAgain()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);
        await k.Withdrawn();

        Assert.Equal([$"thread-{k.T.Thread}"], k.W.Waiting());
    }

    [Fact]
    public async Task FilingQueue_ReplayedFromTheLog_IsTheSameQueue()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing" }, facts = new[] { "Team plan is €12 a seat a month." } });
        await using var _ = writer;
        var people = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var old = await librarian.FilesTheOldPrice(people);
        await librarian.Call("cowork_confirm_card", new { card, topics = new[] { "Pricing and packaging" }, replaces = new[] { new { fact = w.FactsOf(card)[0], replaces = w.FactsOf(old)[0] } } });
        await librarian.Call("cowork_topics", new { action = "add", topic = "Trials" });
        var before = w.App.FilingRows();

        w.App.Services.GetRequiredService<IEventStore>().Replay(w.App.Services.GetServices<IInlineProjection>().OfType<LibraryProjection>().Single(),
            "libraries", "library_team_agents", "library_enabled", "filing_queue", "library_topics", "library_topic_changes", "library_channels", "filing_rounds");

        Assert.Equal(before, w.App.FilingRows());
    }
}
