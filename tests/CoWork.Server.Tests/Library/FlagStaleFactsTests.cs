using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Flag stale facts (docs/build/library.md, slice 6): a fact nobody has confirmed, corrected or replaced in six months, by the server's
/// clock, is flagged as possibly out of date; the card and cowork_catalogue_search say so, and a correction takes the flag off.</summary>
public class FlagStaleFactsTests
{
    static int Flag(PricingCard k) => k.W.App.Services.GetRequiredService<FlagStaleFacts>().FlagWhatIsStale();

    /// <summary>Six months pass and the facts are flagged; then the clock comes back, so people's sign-ins (which expire by the same clock) hold.</summary>
    static void FlaggedSixMonthsLater(PricingCard k, MovableClock clock)
    {
        clock.Pass(TimeSpan.FromDays(184));
        Flag(k);
        clock.Pass(-TimeSpan.FromDays(184));
    }

    [Fact]
    public async Task FlagStaleFacts_AfterSixMonthsUntouched_FlagsTheFacts()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        clock.Pass(TimeSpan.FromDays(184));

        Flag(k);

        Assert.Equivalent(new[] { k.PriceFact, k.DateFact }, k.W.App.Events("FactFlagged").Select(e => e.Str("factId")).ToArray());
    }

    [Fact]
    public async Task FlagStaleFacts_BeforeSixMonths_FlagsNothing()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        clock.Pass(TimeSpan.FromDays(150));

        Assert.Equal(0, Flag(k));
    }

    [Fact]
    public async Task FlagStaleFacts_RunTwice_FlagsAFactOnce()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        clock.Pass(TimeSpan.FromDays(184));
        Flag(k);

        Assert.Equal(0, Flag(k));
    }

    [Fact]
    public async Task AFlaggedFact_IsPossiblyOutOfDateInCatalogueSearch()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        clock.Pass(TimeSpan.FromDays(184));
        Flag(k);
        await k.W.App.SettleViews();

        var (found, _) = await k.T.CatalogueSearch(new { query = "seat" });

        Assert.Contains($"  - {k.PriceFact} (from 2026-10-01; possibly out of date: nobody has confirmed it in six months): Team is €12 a seat.", found);
    }

    [Fact]
    public async Task AFlaggedFact_IsFlaggedOnTheCard()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        FlaggedSixMonthsLater(k, clock);

        Assert.True((await k.CardAs(k.W.Rosa))!.Value.GetProperty("facts")[0].GetProperty("flagged").GetBoolean());
    }

    [Fact]
    public async Task CorrectCard_OfAFlaggedFact_TakesTheFlagOff()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        FlaggedSixMonthsLater(k, clock);

        (await k.Correct(k.W.Rosa, new { facts = new[] { new { factId = k.PriceFact, text = "Team is still €12 a seat." } } })).EnsureSuccessStatusCode();

        Assert.False((await k.CardAs(k.W.Rosa))!.Value.GetProperty("facts")[0].GetProperty("flagged").GetBoolean());
    }
}
