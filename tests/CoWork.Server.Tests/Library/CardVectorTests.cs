using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Vectors for cards (docs/build/library.md, slice 7): cowork_catalogue_search finds a card by what it means as well as by its words,
/// with the same rule for who may see it, and the vectors are part of the catalogue: made again when a card changes or the catalogue is rebuilt.</summary>
public class CardVectorTests
{
    static async Task<ResearcherThread> TeamPlanPriceFiled(TestApp app)
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the Team plan's packaging", await TeamAgentWorld.ResearcherInCheckoutApp(existing: app));
        await t.W.LibraryOn();
        await t.ResolveWithCard(VectorWorld.TeamPlanPrice(), title: "Packaging v3 sign-off");
        await app.SettleVectors();
        return t;
    }

    [Fact]
    public async Task CatalogueSearch_ForWordsNoCardHasButACardMeans_FindsTheCard()
    {
        await using var t = await TeamPlanPriceFiled(FakeEmbedder.Server());

        var (found, _) = await t.CatalogueSearch(new { query = "seat price" });

        Assert.Matches("^1 card for \"seat price\":\n- card-[0-9a-f]{10}: “Packaging v3 sign-off”", found);
    }

    [Fact]
    public async Task CatalogueSearch_ByMeaning_LeavesOutACardAboutSomethingElse()
    {
        await using var t = await TeamPlanPriceFiled(FakeEmbedder.Server());
        await using var other = await ResearcherThread.StartedBy(w => w.Sam, "@researcher settle the upgrade screen's copy", t.W);
        await other.ResolveWithCard(CardWorld.UpgradeCopy());
        await t.W.App.SettleVectors();

        var (found, _) = await t.CatalogueSearch(new { query = "seat price" });

        Assert.DoesNotContain("Upgrade screen copy", found);
    }

    [Fact]
    public async Task CatalogueSearch_ByWordsAndByMeaning_ListsTheCardThatMatchesBothFirst()
    {
        await using var t = await TeamPlanPriceFiled(FakeEmbedder.Server());
        await using var other = await ResearcherThread.StartedBy(w => w.Sam, "@researcher what do seats cost?", t.W);
        await other.ResolveWithCard(new { topics = new[] { "Plans" }, facts = new[] { "Team seats cost €12 a month." } }, title: "Seat cost");
        await t.W.App.SettleVectors();

        var (found, _) = await t.CatalogueSearch(new { query = "seat cost" });

        Assert.Matches("^2 cards for \"seat cost\":\n- card-[0-9a-f]{10}: “Seat cost”.*(\n.*)*\n- card-[0-9a-f]{10}: “Packaging v3 sign-off”", found);
    }

    [Fact]
    public async Task CatalogueSearch_ByMeaning_ForACardFromAPrivateChannelTheAgentIsntIn_FindsNothing()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 3, existing: FakeEmbedder.Server());
        await w.LibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        await leads.ResolveWithCard(VectorWorld.TeamPlanPrice(), title: "Packaging v3 sign-off");
        await using var writer = await w.WritersThread();
        await w.App.SettleVectors();

        var (found, _) = await writer.CatalogueSearch(new { query = "seat price" });

        Assert.Equal("No cards for \"seat price\" in what writer may see.", found);
    }

    [Fact]
    public async Task CatalogueSearch_WhenTheModelCantBeFetched_FindsCardsByTheirWords()
    {
        var models = Directory.CreateTempSubdirectory("cowork-models-").FullName;
        var app = new TestApp(settings: new Dictionary<string, string>
        {
            [TestApp.VectorsSetting] = "on", ["COWORK_LIBRARY__MODELS"] = models, ["COWORK_LIBRARY__MODELURL"] = "http://127.0.0.1:9/nothing-listens-here/",
        });
        await using var t = await TeamPlanPriceFiled(app);

        var (found, _) = await t.CatalogueSearch(new { query = "seat" });

        Assert.StartsWith("1 card for \"seat\":", found);
    }

    [Fact]
    public async Task CardVector_AfterItsThreadIsRenamed_IsMadeFromTheNewTitle()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy", await TeamAgentWorld.ResearcherInCheckoutApp(existing: FakeEmbedder.Server()));
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());
        await t.W.App.SettleVectors();

        (await t.W.Rosa.Http.PutAsJsonAsync($"/api/threads/{t.Thread}/title", new { title = "Lisbon office move" })).EnsureSuccessStatusCode();
        await t.W.App.SettleVectors();
        var (found, _) = await t.CatalogueSearch(new { query = "desk floor" });

        Assert.StartsWith("1 card for \"desk floor\":\n- card-", found);
    }

    [Fact]
    public async Task Catalogue_Rebuilt_MakesTheSameVectorsAgain()
    {
        await using var t = await TeamPlanPriceFiled(FakeEmbedder.Server());
        var before = t.W.App.CardVectorRows();
        Assert.Single(before);          // the card had its vector

        await t.W.App.Services.GetRequiredService<ProjectionRunner>().RebuildAsync("catalogue");
        await t.W.App.SettleVectors();

        Assert.Equal(before, t.W.App.CardVectorRows());
    }

    [Fact]
    public async Task CardVector_WhenTheCardIsWithdrawn_GoesWithIt()
    {
        await using var k = await PricingCard.Resolved(await TeamAgentWorld.ResearcherInCheckoutApp(existing: FakeEmbedder.Server()));
        await k.W.App.SettleVectors();
        Assert.Single(k.W.App.CardVectorRows());          // the card had its vector

        await k.Redact(k.PricePost);
        await k.Withdrawn();
        await k.W.App.SettleVectors();

        Assert.Empty(k.W.App.CardVectorRows());
    }

    [Fact]
    public async Task CardVector_AfterACorrection_IsMadeFromTheCorrectedFacts()
    {
        await using var k = await PricingCard.Resolved(await TeamAgentWorld.ResearcherInCheckoutApp(existing: FakeEmbedder.Server()));
        await k.W.App.SettleVectors();

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is €12 a seat at the Lisbon office desk." } }, removeTopics = Array.Empty<string>() })).EnsureSuccessStatusCode();
        await k.W.App.SettleVectors();
        var (found, _) = await k.T.CatalogueSearch(new { query = "desk floor" });

        Assert.StartsWith("1 card for \"desk floor\":", found);
    }
}
