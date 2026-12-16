using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Correct card (docs/build/library.md, slice 6): a person who sees every source of a card changes a fact's words or date, or takes a fact
/// or a topic off it. People only; the card says who corrected it.</summary>
public class CorrectCardTests
{
    [Fact]
    public async Task CorrectCard_AFactsWords_ChangesThemInTheCatalogue()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is €12 a seat, billed yearly." } } })).EnsureSuccessStatusCode();

        Assert.Equal(["Team is €12 a seat, billed yearly.", "The new price starts on 1 October."], await k.FactsAs(k.W.Sam));
    }

    [Fact]
    public async Task CorrectCard_AFactsDate_ChangesTheDayItHoldsFrom()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, holdsFrom = "2026-10-01" } } })).EnsureSuccessStatusCode();

        Assert.Equal("2026-10-01", (await k.CardAs(k.W.Rosa))!.Value.GetProperty("facts")[1].GetProperty("holdsFrom").GetString());
    }

    [Fact]
    public async Task CorrectCard_SaysWhoCorrectedIt()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is €12 a seat, billed yearly." } } })).EnsureSuccessStatusCode();

        Assert.Equal("Rosa", (await k.CardAs(k.W.Sam))!.Value.GetProperty("correctedBy").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task CorrectCard_RemovingAFact_TakesItOffTheCard()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, remove = true } } })).EnsureSuccessStatusCode();

        Assert.Equal(["Team is €12 a seat."], await k.FactsAs(k.W.Rosa));
    }

    [Fact]
    public async Task CorrectCard_RemovingATopic_TakesTheCardOutOfThatTopic()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { removeTopics = new[] { "upgrades" } })).EnsureSuccessStatusCode();
        await k.W.App.SettleViews();

        Assert.Equal([("Pricing", 1)], await k.W.Rosa.LibraryTopics(k.W.ProjectId));
    }

    [Fact]
    public async Task CorrectCard_TheOldWords_AreNoLongerFound()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, text = "The new price starts with the next invoice." } } })).EnsureSuccessStatusCode();
        await k.W.App.SettleViews();
        var (found, _) = await k.T.CatalogueSearch(new { query = "October" });

        Assert.Equal("No cards for \"October\" in what researcher may see.", found);
    }

    [Fact]
    public async Task CatalogueSearch_ACorrectedCard_SaysWhoCorrectedIt()
    {
        await using var k = await PricingCard.Resolved();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is €12 a seat, billed yearly." } } })).EnsureSuccessStatusCode();
        await k.W.App.SettleViews();
        var (found, _) = await k.T.CatalogueSearch(new { query = "yearly" });

        Assert.Contains("drafted by researcher, unconfirmed, corrected by Rosa)", found);
    }

    [Fact]
    public async Task CorrectCard_BySomeoneWhoDoesntSeeEverySource_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.LibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        await leads.ResolveWithCard(CardWorld.UpgradeCopy());
        var card = w.App.Events("CardDrafted").Single().Str("cardId");

        var r = await w.Sam.Http.PostAsJsonAsync($"/api/projects/{w.ProjectId}/library/cards/{card}/corrections", new { removeTopics = new[] { "Upgrades" } });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task CorrectCard_ByAnAgent_IsRefused()
    {
        await using var k = await PricingCard.Resolved();
        CorrectionDecision decision = new([]);

        k.W.App.Services.GetRequiredService<IEventStore>().Append(d =>
            (decision = CardCorrections.Decide(d, k.W.ProjectId, k.CardId, k.W.ResearcherId, new CardCorrection([new FactCorrection(k.PriceFact, Text: "Team is free.")], []))).Events);

        Assert.Equal((403, "Only people correct cards. An agent can say what's wrong in the card's thread."), (decision.Status, decision.Refused));
    }

    [Fact]
    public async Task CorrectCard_RemovingItsLastFact_IsRefused()
    {
        await using var k = await PricingCard.Resolved();

        var r = await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, remove = true }, new { factId = k.DateFact, remove = true } } });

        Assert.Equal((HttpStatusCode.BadRequest, "A card keeps at least one fact."), (r.StatusCode, await Error(r)));
    }

    [Fact]
    public async Task CorrectCard_WithADateThatIsntOne_IsRefused()
    {
        await using var k = await PricingCard.Resolved();

        var r = await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, holdsFrom = "next month" } } });

        Assert.Equal((HttpStatusCode.BadRequest, "\"next month\" isn't a date (yyyy-mm-dd)."), (r.StatusCode, await Error(r)));
    }

    [Fact]
    public async Task CorrectCard_OfAWithdrawnCard_IsRefused()
    {
        await using var k = await PricingCard.Resolved();
        await k.Redact(k.PricePost);

        var r = await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, text = "It starts in October." } } });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task CorrectCard_WithTheLibraryOff_CorrectsIt()
    {
        await using var k = await PricingCard.Resolved();
        (await k.W.Alex.Http.PutAsJsonAsync($"/api/projects/{k.W.ProjectId}/library", new { on = false })).EnsureSuccessStatusCode();

        var r = await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.DateFact, text = "It starts in October." } } });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Catalogue_RebuiltAfterACorrection_IsTheSameCatalogue()
    {
        await using var k = await PricingCard.Resolved();
        (await k.Correct(k.W.Rosa, new { facts = new object[] { new { factId = k.PriceFact, text = "Team is €12 a seat, billed yearly.", holdsFrom = (string?)null }, new { factId = k.DateFact, remove = true } },
            removeTopics = new[] { "Upgrades" } })).EnsureSuccessStatusCode();
        await k.W.App.SettleViews();
        var before = k.W.App.CatalogueRows();

        await k.W.App.Services.GetRequiredService<ProjectionRunner>().RebuildAsync("catalogue");

        Assert.Equal(before, k.W.App.CatalogueRows());
    }

    static async Task<string?> Error(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString();
}
