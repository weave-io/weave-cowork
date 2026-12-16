using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>
/// Withdrawing and correcting cards (Library, slice 6): Rosa asks the researcher about Team's price in #checkout-app with the Checkout app's
/// library on. In the thread she says the price (<see cref="PricePost"/>), Sam says when it starts (<see cref="DatePost"/>) and Rosa thanks him
/// (<see cref="Thanks"/>, which no fact cites). The researcher resolves it with a card under Pricing and Upgrades: "Team is €12 a seat." from the
/// price post only, and "The new price starts on 1 October." from the date post only.
/// </summary>
public sealed record PricingCard(ResearcherThread T, long PricePost, long DatePost, long Thanks, string CardId, string PriceFact, string DateFact) : IAsyncDisposable
{
    public TeamAgentWorld W => T.W;

    public static async Task<PricingCard> Resolved(TeamAgentWorld? w = null)
    {
        var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher write down what we settled for Team's price", w);
        await t.W.LibraryOn();
        var price = (await t.W.Rosa.Post(t.W.Channel, "Team is €12 a seat, not €10.", t.Thread)).GetProperty("id").GetInt64();
        var date = (await t.W.Sam.Post(t.W.Channel, "It starts on 1 October.", t.Thread)).GetProperty("id").GetInt64();
        var thanks = (await t.W.Rosa.Post(t.W.Channel, "Thanks Sam.", t.Thread)).GetProperty("id").GetInt64();
        await t.ResolveWithCard(new
        {
            topics = new[] { "Pricing", "Upgrades" },
            facts = new object[]
            {
                new { text = "Team is €12 a seat.", holdsFrom = "2026-10-01", posts = new[] { price } },
                new { text = "The new price starts on 1 October.", posts = new[] { date } },
            },
        }, title: "Team price");
        var facts = t.W.App.Events("FactRecorded");
        return new PricingCard(t, price, date, thanks, t.W.App.Events("CardDrafted").Single().Str("cardId")!, facts[0].Str("factId")!, facts[1].Str("factId")!);
    }

    /// <summary>A pricing card in a server whose clock the test moves.</summary>
    public static async Task<PricingCard> Resolved(MovableClock clock) =>
        await Resolved(await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(services: s => s.AddSingleton<TimeProvider>(clock))));

    /// <summary>Rosa redacts one of her posts.</summary>
    public async Task Redact(long post) => (await W.Rosa.Http.PostAsync($"/api/posts/{post}/redact", null)).EnsureSuccessStatusCode();

    /// <summary>The card's withdrawal, once Withdraw on removal has sent it.</summary>
    public async Task<StoredEvent> Withdrawn()
    {
        await W.App.UntilRecorded("CardWithdrawn");
        return W.App.Events("CardWithdrawn").Single();
    }

    /// <summary><paramref name="who"/> corrects the card; the answer, as it is.</summary>
    public Task<HttpResponseMessage> Correct(Person who, object correction) =>
        who.Http.PostAsJsonAsync($"/api/projects/{W.ProjectId}/library/cards/{CardId}/corrections", correction);

    /// <summary>The card as <paramref name="who"/> reads it in the Library screen; null when they don't see it.</summary>
    public async Task<JsonElement?> CardAs(Person who)
    {
        await W.App.SettleViews();
        foreach (var k in (await who.LibraryCards(W.ProjectId)).GetProperty("cards").EnumerateArray())
            if (k.GetProperty("id").GetString() == CardId) return k;
        return null;
    }

    /// <summary>The card's facts' words as <paramref name="who"/> reads them.</summary>
    public async Task<List<string>> FactsAs(Person who) =>
        (await CardAs(who))?.GetProperty("facts").EnumerateArray().Select(f => f.GetProperty("text").GetString()!).ToList() ?? [];

    public ValueTask DisposeAsync() => T.DisposeAsync();
}
