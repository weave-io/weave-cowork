using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>The Catalogue (docs/build/library.md, slice 3): cards and facts from library-{project}, found by their words and topics, and seen only
/// by someone who sees every one of a card's sources, person or agent.</summary>
public class CatalogueTests
{
    [Fact]
    public async Task CatalogueSearch_ByAFactsWords_FindsTheCard()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var (found, _) = await t.CatalogueSearch(new { query = "button" });

        Assert.Matches("^1 card for \"button\":\n- card-[0-9a-f]{10}: “Upgrade screen copy” \\(thread \\d+ in #checkout-app, Checkout app; drafted by researcher, unconfirmed\\)\\. Topics: Upgrades\\.\n"
            + "  - fact-[0-9a-f]{10} \\(from 2026-12-14\\): The upgrade button says \"Move to Team\"\\.\n", found);
    }

    /// <summary>A fact is what an agent wrote, mentions included: an answer that copies one must not give the agent it mentions work.</summary>
    [Fact]
    public async Task CatalogueSearch_ThatFindsACard_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var (found, _) = await t.CatalogueSearch(new { query = "button" });

        Assert.EndsWith(Mcp.MentionHow, found);
    }

    [Fact]
    public async Task CatalogueSearch_ByItsThreadsTitle_FindsTheCard()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var (found, _) = await t.CatalogueSearch(new { query = "upgrade screen copy" });

        Assert.StartsWith("1 card for \"upgrade screen copy\":", found);
    }

    [Fact]
    public async Task CatalogueSearch_AfterItsThreadIsRenamed_FindsTheCardByItsNewName()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        (await t.W.Rosa.Http.PutAsJsonAsync($"/api/threads/{t.Thread}/title", new { title = "Team upsell wording" })).EnsureSuccessStatusCode();
        var (found, _) = await t.CatalogueSearch(new { query = "upsell wording" });

        Assert.Contains("“Team upsell wording”", found);
    }

    [Fact]
    public async Task CatalogueSearch_ByATopicInAnotherCase_FindsItsCards()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var (found, _) = await t.CatalogueSearch(new { topic = "UPGRADES" });

        Assert.StartsWith("1 card for the topic UPGRADES:", found);
    }

    [Fact]
    public async Task CatalogueSearch_ForWordsNoCardHas_FindsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());

        var (found, _) = await t.CatalogueSearch(new { query = "refunds" });

        Assert.Equal("No cards for \"refunds\" in what researcher may see.", found);
    }

    [Fact]
    public async Task CatalogueSearch_ForACardFromAPrivateChannelTheAgentIsntIn_FindsNothing()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy", await TeamAgentWorld.ResearcherInCheckoutApp(slots: 3));
        await t.W.LibraryOn();
        await using var leads = await t.W.ThreadInPrivateLeads();
        await leads.ResolveWithCard(CardWorld.UpgradeCopy(), title: "Upgrade copy for leads");
        await using var writer = await t.W.WritersThread();

        var (found, _) = await writer.CatalogueSearch(new { query = "button" });

        Assert.Equal("No cards for \"button\" in what writer may see.", found);
    }

    [Fact]
    public async Task LibraryCards_FromAPrivateChannel_ArentSeenBySomeoneOutsideIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.LibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        await leads.ResolveWithCard(CardWorld.UpgradeCopy());
        await w.App.SettleViews();

        Assert.Empty(await w.Sam.CardTitles(w.ProjectId, "Upgrades"));
    }

    [Fact]
    public async Task LibraryCards_FromAPrivateChannel_AreSeenBySomeoneInIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.LibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        await leads.ResolveWithCard(CardWorld.UpgradeCopy());
        await w.App.SettleViews();

        Assert.Equal(["Upgrade screen copy"], await w.Rosa.CardTitles(w.ProjectId, "Upgrades"));
    }

    [Fact]
    public async Task LibraryTopics_FromAPrivateChannel_AreNotCountedForSomeoneOutsideIt()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(CardWorld.UpgradeCopy());
        await using var leads = await t.W.ThreadInPrivateLeads();
        await leads.ResolveWithCard(new { topics = new[] { "upgrades", "Budgets" }, facts = new[] { "The upgrade discount is 20% for a year." } });
        await t.W.App.SettleViews();

        Assert.Equal([("Upgrades", 1)], await t.W.Sam.LibraryTopics(t.W.ProjectId));
    }

    [Fact]
    public async Task LibraryTopics_CountACardUnderEachOfItsTopics_ByTheNameFirstGiven()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(new { topics = new[] { "Upgrades", "Pricing and packaging" }, facts = new[] { "Team is €12 a seat." } });
        await using var leads = await t.W.ThreadInPrivateLeads();
        await leads.ResolveWithCard(new { topics = new[] { "upgrades" }, facts = new[] { "The upgrade discount is 20% for a year." } });
        await t.W.App.SettleViews();

        Assert.Equal([("Pricing and packaging", 1), ("Upgrades", 2)], await t.W.Rosa.LibraryTopics(t.W.ProjectId));
    }

    [Fact]
    public async Task LibraryCards_OfAProjectSomeoneIsntIn_AreRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        var jo = await t.W.App.Join(t.W.Alex, "jo", "Jo");

        var r = await jo.Http.GetAsync($"/api/projects/{t.W.ProjectId}/library/cards");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Catalogue_Rebuilt_IsTheSameCatalogue()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        await t.ResolveWithCard(new { topics = new[] { "Upgrades", "Pricing and packaging" }, facts = new object[] { "Team is €12 a seat.", new { text = "Starts 1 Oct.", holdsFrom = "2026-10-01", posts = new[] { t.Thread } } } });
        await t.W.App.SettleViews();
        var before = t.W.App.CatalogueRows();

        await t.W.App.Services.GetRequiredService<ProjectionRunner>().RebuildAsync("catalogue");

        Assert.Equal(before, t.W.App.CatalogueRows());
    }
}
