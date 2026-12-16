using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Withdraw on removal (docs/build/library.md, slice 6): whenever a source of a card goes away (a post a fact cites, or the thread's
/// opening post, redacted or deleted; the channel deleted), the card is withdrawn at once, with the library on or off, and nothing it said from
/// what went away can be read again.</summary>
public class WithdrawOnRemovalTests
{
    [Fact]
    public async Task Redaction_OfAPostAFactCites_WithdrawsTheCard()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);

        var withdrawn = await k.Withdrawn();
        Assert.Equal(($"library-{k.W.ProjectId}", k.CardId, "redacted", k.PricePost), (withdrawn.StreamId, withdrawn.Str("cardId"), withdrawn.Str("why"), withdrawn.LongOrNull("postId")));
    }

    [Fact]
    public async Task Redaction_OfAPostAFactCites_HidesTheCardInTheCommitThatRedactsIt()
    {
        await using var k = await PricingCard.Resolved();
        await k.W.App.SettleViews();

        await k.Redact(k.PricePost);
        var cards = await k.W.Rosa.LibraryCards(k.W.ProjectId);          // no waiting: not for the automation, not for the catalogue

        Assert.Empty(cards.GetProperty("cards").EnumerateArray());
    }

    [Fact]
    public async Task CardWithdrawn_SaysWhichFactsCameOnlyFromTheRedactedPost()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);

        Assert.Equal($"[\"{k.PriceFact}\"]", (await k.Withdrawn()).Data.GetProperty("removedFacts").GetRawText());
    }

    [Fact]
    public async Task CardWithdrawn_SaysWhatItWasWrittenFrom_SoItCanBeFiledAgain()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);

        var source = (await k.Withdrawn()).Data.GetProperty("source");
        Assert.Equal(("thread", k.T.Thread, k.W.Channel), (source.GetProperty("kind").GetString(), source.GetProperty("threadId").GetInt64(), source.GetProperty("channelId").GetInt64()));
    }

    [Fact]
    public async Task Redaction_OfAPostNoFactCites_LeavesTheCard()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.Thanks);
        var withdrew = k.W.App.Services.GetRequiredService<WithdrawOnRemoval>().WithdrawWhatIsDue();

        Assert.Equal((0, 2), (withdrew, (await k.FactsAs(k.W.Rosa)).Count));
    }

    [Fact]
    public async Task Deletion_OfAPostAFactCites_WithdrawsTheCard()
    {
        await using var k = await PricingCard.Resolved();

        (await k.W.Sam.Http.DeleteAsync($"/api/posts/{k.DatePost}")).EnsureSuccessStatusCode();

        var withdrawn = await k.Withdrawn();
        Assert.Equal(("deleted", k.DatePost), (withdrawn.Str("why"), withdrawn.LongOrNull("postId")));
    }

    [Fact]
    public async Task Deletion_OfTheThreadsOpeningPost_WithdrawsTheCardWithAllItsFacts()
    {
        await using var k = await PricingCard.Resolved();

        (await k.W.Rosa.Http.DeleteAsync($"/api/posts/{k.T.Thread}")).EnsureSuccessStatusCode();

        Assert.Equal($"[\"{string.Join("\",\"", new[] { k.PriceFact, k.DateFact }.Order(StringComparer.Ordinal))}\"]",
            (await k.Withdrawn()).Data.GetProperty("removedFacts").GetRawText());
    }

    [Fact]
    public async Task ChannelDeleted_WithdrawsItsCards()
    {
        await using var k = await PricingCard.Resolved();

        (await k.W.Alex.Http.DeleteAsync($"/api/channels/{k.W.Channel}")).EnsureSuccessStatusCode();

        Assert.Equal("channel deleted", (await k.Withdrawn()).Str("why"));
    }

    [Fact]
    public async Task Redaction_WithTheLibraryOff_StillWithdrawsTheCard()
    {
        await using var k = await PricingCard.Resolved();
        (await k.W.Alex.Http.PutAsJsonAsync($"/api/projects/{k.W.ProjectId}/library", new { on = false })).EnsureSuccessStatusCode();

        await k.Redact(k.PricePost);

        Assert.Equal(k.CardId, (await k.Withdrawn()).Str("cardId"));
    }

    [Fact]
    public async Task Redaction_TheWithdrawnFactsWords_AreNotFoundByCatalogueSearch()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);
        await k.Withdrawn();
        await k.W.App.SettleViews();
        var (found, _) = await k.T.CatalogueSearch(new { query = "seat" });

        Assert.Equal("No cards for \"seat\" in what researcher may see.", found);
    }

    [Fact]
    public async Task Redaction_TheWithdrawnFactsWords_AreLeftInNoneOfTheCataloguesRows()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);
        await k.Withdrawn();
        await k.W.App.SettleViews();

        Assert.DoesNotContain("€12", k.W.App.CatalogueRows());
    }

    [Fact]
    public async Task Redaction_RewritesTheWordsOfAFactThatCitedIt_InItsEvents()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);

        Assert.Equal(["[redacted]", "The new price starts on 1 October."], k.W.App.Events("FactRecorded").Select(f => f.Str("text")));
    }

    [Fact]
    public async Task Redaction_RewritesTheWordsOfACorrectionOfAFactThatCitedIt()
    {
        await using var k = await PricingCard.Resolved();
        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is €12 a seat, billed yearly." } } })).EnsureSuccessStatusCode();

        await k.Redact(k.PricePost);

        Assert.Equal("[redacted]", k.W.App.Events("CardCorrected").Single().Data.GetProperty("facts")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Withdrawn_ShowsInTheLibrarysBanner_WithHowManyFactsCameOnlyFromThePost()
    {
        await using var k = await PricingCard.Resolved();

        await k.Redact(k.PricePost);
        await k.Withdrawn();
        await k.W.App.SettleViews();
        var banner = (await k.W.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{k.W.ProjectId}/library/topics")).GetProperty("withdrawn")[0];

        Assert.Equal(("Team price", "checkout-app", "redacted", 2, 1),
            (banner.GetProperty("title").GetString(), banner.GetProperty("channelName").GetString(), banner.GetProperty("why").GetString(), banner.GetProperty("facts").GetInt32(), banner.GetProperty("factsOnly").GetInt32()));
    }

    [Fact]
    public async Task DraftCard_CitingARedactedPost_LeavesThePostOut()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher settle the upgrade screen's copy");
        await t.W.LibraryOn();
        var said = (await t.W.Rosa.Post(t.W.Channel, "The button says Move to Team.", t.Thread)).GetProperty("id").GetInt64();
        (await t.W.Rosa.Http.PostAsync($"/api/posts/{said}/redact", null)).EnsureSuccessStatusCode();

        await t.ResolveWithCard(CardWorld.UpgradeCopy(said));

        Assert.Equal("[]", t.W.App.Events("FactRecorded").Single().Data.GetProperty("posts").GetRawText());
    }

    [Fact]
    public async Task Catalogue_RebuiltAfterAWithdrawal_IsTheSameCatalogue()
    {
        await using var k = await PricingCard.Resolved();
        await using var other = await k.W.ThreadInPrivateLeads();
        await other.ResolveWithCard(CardWorld.UpgradeCopy());
        await k.Redact(k.PricePost);
        await k.Withdrawn();
        await k.W.App.SettleViews();
        var before = k.W.App.CatalogueRows();

        await k.W.App.Services.GetRequiredService<ProjectionRunner>().RebuildAsync("catalogue");

        Assert.Equal(before, k.W.App.CatalogueRows());
    }

    [Fact]
    public async Task CardSources_Rebuilt_StillKnowsTheCardIsWithdrawn()
    {
        await using var k = await PricingCard.Resolved();
        await k.Redact(k.PricePost);
        await k.Withdrawn();

        k.W.App.Services.GetRequiredService<IEventStore>().Replay(k.W.App.Services.GetServices<IInlineProjection>().OfType<CardSources>().Single(), CardSources.Tables);

        Assert.Equal((1, (string?)null), k.W.App.Sql().QuerySingle<(int, string?)>("SELECT withdrawn, due FROM library_cards WHERE card_id=@id", new { id = k.CardId }));
    }
}
