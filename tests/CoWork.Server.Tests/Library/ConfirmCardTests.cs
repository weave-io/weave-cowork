using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Library;

/// <summary>Confirm card (docs/build/library.md, slices 4 and 5): the librarian confirms a card an agent drafted as it resolved its thread, puts
/// it under the project's topics and links what its facts replace.</summary>
public class ConfirmCardTests
{
    [Fact]
    public async Task ConfirmCard_WithTheProjectsTopic_PutsTheDraftUnderIt()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing" }, facts = new[] { "Team plan is €12 a seat a month." } });
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_confirm_card", new { card, topics = new[] { "Pricing and packaging" } });
        await w.App.SettleViews();

        Assert.Equal([("Pricing and packaging", 1)], await w.Rosa.LibraryTopics(w.ProjectId));
    }

    [Fact]
    public async Task ConfirmCard_MarksTheCardConfirmed()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_confirm_card", new { card });
        await w.App.SettleViews();

        var cards = (await w.Rosa.LibraryCards(w.ProjectId, "Upgrades")).GetProperty("cards");
        Assert.True(cards[0].GetProperty("confirmed").GetBoolean());
    }

    [Fact]
    public async Task ConfirmCard_EmptiesTheQueue()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_confirm_card", new { card });

        Assert.Empty(w.Waiting());
    }

    [Fact]
    public async Task ConfirmCard_LinkingAFact_RecordsWhatItReplaces()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing" }, facts = new[] { "Team plan is €12 a seat a month." } });
        await using var _ = writer;
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var old = w.FactsOf(await librarian.FilesTheOldPrice(launch))[0];
        var twelve = w.FactsOf(card)[0];

        await librarian.Call("cowork_confirm_card", new { card, topics = new[] { "Pricing and packaging" }, replaces = new[] { new { fact = twelve, replaces = old } } });

        var data = JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT data FROM events WHERE type='FactReplaced'")!).RootElement;
        Assert.Equal((twelve, old, card), (data.GetProperty("factId").GetString(), data.GetProperty("replaces").GetString(), data.GetProperty("cardId").GetString()));
    }

    [Fact]
    public async Task ConfirmCard_LinkingAFactThatIsntTheCards_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();
        var own = w.FactsOf(card)[0];

        var (text, error) = await librarian.Call("cowork_confirm_card", new { card, replaces = new[] { new { fact = "fact-0000000000", replaces = own } } });

        Assert.True(error);
        Assert.Equal($"fact-0000000000 isn't one of {card}'s facts: it has {own}.", text);
    }

    [Fact]
    public async Task ConfirmCard_ConfirmedAlready_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.Call("cowork_confirm_card", new { card });

        var (text, error) = await librarian.Call("cowork_confirm_card", new { card });

        Assert.True(error);
        Assert.Equal($"{card} was confirmed already.", text);
    }

    [Fact]
    public async Task ConfirmCard_ForADraftInAPrivateChannelSomeoneWhoReadsTheThreadDoesntSee_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, leads) = await w.DraftInPrivateLeads();
        await using var _ = leads;
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_confirm_card", new { card });

        Assert.True(error);
        Assert.Equal($"{card} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.", text);
    }
}
