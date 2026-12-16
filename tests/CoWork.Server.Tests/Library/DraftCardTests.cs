using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Draft card (docs/build/library.md, slice 3): an agent files its own thread's card as it resolves it, through cowork_resolve_thread.
/// Library decides the draft on its own, beside Conversation's outcome: a refused draft never stops the thread resolving.</summary>
public class DraftCardTests
{
    [Fact]
    public async Task DraftCard_WhenTheLibraryIsOn_DraftsTheCardInTheProjectsLibrary()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var drafted = t.W.App.Events("CardDrafted").Single();
        var source = drafted.Data.GetProperty("source");
        Assert.Equal(($"library-{t.W.ProjectId}", t.W.ResearcherId, "thread", t.Thread, t.W.Channel, "Upgrades"),
            (drafted.StreamId, drafted.Long("agentId"), source.GetProperty("kind").GetString(), source.GetProperty("threadId").GetInt64(), source.GetProperty("channelId").GetInt64(),
             drafted.Data.GetProperty("topics")[0].GetString()));
    }

    [Fact]
    public async Task DraftCard_WithAFact_RecordsItWithItsDateAndPosts()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        await t.ResolveWithCard(CardWorld.UpgradeCopy(t.Thread));

        var fact = t.W.App.Events("FactRecorded").Single();
        Assert.Equal((t.W.App.Events("CardDrafted").Single().Str("cardId"), "The upgrade button says \"Move to Team\".", "2026-12-14", $"[{t.Thread}]"),
            (fact.Str("cardId"), fact.Str("text"), fact.Str("holdsFrom"), fact.Data.GetProperty("posts").GetRawText()));
    }

    [Fact]
    public async Task DraftCard_WhenTheLibraryIsOn_SaysTheCardIsInTheLibraryUnconfirmed()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        var (said, error) = await t.ResolveWithCard(CardWorld.UpgradeCopy());

        Assert.False(error);
        Assert.Matches("^Thread \\d+ is done: \"Upgrade screen copy\"\\. .* Its card card-[0-9a-f]{10} is in Checkout app's library, unconfirmed until the librarian confirms it\\.$", said);
    }

    [Fact]
    public async Task DraftCard_WhenTheLibraryIsOff_ResolvesWithoutACard()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");

        var (said, error) = await t.ResolveWithCard(CardWorld.UpgradeCopy());

        Assert.Equal((false, 1, 0), (error, t.W.App.Events("ThreadResolved").Count, t.W.App.Events("CardDrafted").Count));
        Assert.EndsWith("No card was filed: Checkout app's library is off, so no card was drafted.", said);
    }

    [Fact]
    public async Task DraftCard_FromAnAgentNotInTheThread_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        var store = t.W.App.Services.GetRequiredService<IEventStore>();
        CardDecision? decided = null;

        store.Append(d => (decided = Cards.Decide(d, new DraftCard(t.Thread, t.W.Rosa.Id, CardDraft.From(JsonSerializer.SerializeToNode(CardWorld.UpgradeCopy()))!))).Events);

        Assert.Equal(($"Only an agent that takes part in thread {t.Thread} drafts its card.", 0), (decided!.Refused, t.W.App.Events("CardDrafted").Count));
    }

    [Fact]
    public async Task DraftCard_WhenRefused_StillResolvesTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        var (said, _) = await t.ResolveWithCard(new { topics = new[] { "Upgrades" }, facts = Array.Empty<object>() });

        Assert.Equal((1, 0), (t.W.App.Events("ThreadResolved").Count, t.W.App.Events("CardDrafted").Count));
        Assert.EndsWith("No card was filed: A card needs at least one fact.", said);
    }

    [Fact]
    public async Task Resolve_WithoutACard_DraftsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        await t.Resolve();

        Assert.Empty(t.W.App.Events("CardDrafted"));
    }

    [Fact]
    public async Task DraftCard_CitingAPostOutsideTheThread_LeavesThatPostOut()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        var elsewhere = (await t.W.Sam.Post(t.W.Channel, "Unrelated: lunch at noon.")).GetProperty("id").GetInt64();

        var (said, _) = await t.ResolveWithCard(CardWorld.UpgradeCopy(t.Thread, elsewhere));

        Assert.Equal($"[{t.Thread}]", t.W.App.Events("FactRecorded").Single().Data.GetProperty("posts").GetRawText());
        Assert.EndsWith($"Posts {elsewhere} aren't in thread {t.Thread}, so no fact cites them.", said);
    }

    [Fact]
    public async Task DraftCard_WithTheSameTopicTwiceInAnotherCase_KeepsItOnce()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        await t.ResolveWithCard(new { topics = new[] { "  Upgrades ", "upgrades", "Pricing  and packaging" }, facts = new[] { "Team is €12 a seat." } });

        Assert.Equal("[\"Upgrades\",\"Pricing and packaging\"]", t.W.App.Events("CardDrafted").Single().Data.GetProperty("topics").GetRawText());
    }

    [Fact]
    public async Task DraftCard_WithAHoldsFromThatIsntADate_RecordsTheFactWithoutOne()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();

        await t.ResolveWithCard(new { topics = new[] { "Upgrades" }, facts = new[] { new { text = "Team is €12 a seat.", holdsFrom = "next autumn" } } });

        Assert.Null(t.W.App.Events("FactRecorded").Single().Str("holdsFrom"));
    }
}
