using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using CoWork.Server.Tests.Artifacts;

namespace CoWork.Server.Tests.Library;

/// <summary>Cards the librarian filed and what slice 6 does with cards (docs/build/library.md): a filed card goes when its source does, as a
/// drafted one does; a withdrawn card's thread waits to be filed again and the banner says when it was; a source that itself went away doesn't
/// wait again; and the librarian confirming or replacing a fact keeps it from being flagged as stale.</summary>
public class FiledCardWithdrawalTests
{
    /// <summary>Rosa and Alex settle the launch price; the librarian files it with one fact from Alex's answer. The answer's id, the card's.</summary>
    static async Task<(TeamAgentWorld W, ResearcherThread Librarian, long Thread, long Answer, string Card)> AFiledCard()
    {
        var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle(title: "Packaging for launch");
        var answer = w.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE thread_id=@thread ORDER BY id LIMIT 1", new { thread });
        var librarian = await w.TheLibrarianAtWork();
        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" },
            facts = new[] { new { text = "Existing customers keep €10 until renewal.", posts = new[] { answer } } } });
        Assert.False(error, text);
        return (w, librarian, thread, answer, w.App.Sql().ExecuteScalar<string>("SELECT card_id FROM filing_queue WHERE kind='thread' AND ref_id=@thread", new { thread })!);
    }

    [Fact]
    public async Task Redaction_OfAPostAFiledCardCites_WithdrawsTheCard()
    {
        var (w, librarian, _, answer, card) = await AFiledCard();
        await using var _l = librarian;

        (await w.Alex.Http.PostAsync($"/api/posts/{answer}/redact", null)).EnsureSuccessStatusCode();
        await w.App.UntilRecorded("CardWithdrawn");

        Assert.Equal(card, w.App.Events("CardWithdrawn").Single().Str("cardId"));
    }

    [Fact]
    public async Task FilingQueue_AFiledCardWithdrawnBecauseAPostWasRedacted_PutsItsThreadBack()
    {
        var (w, librarian, thread, answer, _) = await AFiledCard();
        await using var _l = librarian;

        (await w.Alex.Http.PostAsync($"/api/posts/{answer}/redact", null)).EnsureSuccessStatusCode();
        await w.App.UntilRecorded("CardWithdrawn");

        Assert.Equal([$"thread-{thread}"], w.Waiting());
    }

    [Fact]
    public async Task Withdrawals_OfACardWhoseThreadWasFiledAgain_SayWhenItWasRefiled()
    {
        var (w, librarian, thread, answer, _) = await AFiledCard();
        await using var _l = librarian;
        (await w.Alex.Http.PostAsync($"/api/posts/{answer}/redact", null)).EnsureSuccessStatusCode();
        await w.App.UntilRecorded("CardWithdrawn");

        await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "Team plan is €10 a seat a month." } });
        await w.App.SettleViews();

        var topics = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}/library/topics");
        Assert.Equal(JsonValueKind.Number, topics.GetProperty("withdrawn")[0].GetProperty("refiledAt").ValueKind);
    }

    /// <summary>The researcher shows a page in Rosa's thread with the library on, and files a card about the artifact's first version.</summary>
    static async Task<(ResearcherThread T, string Card)> AnArtifactFiled()
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance", await FilingWorld.CheckoutAppWithItsLibraryOn());
        await t.Box.Say("Here is the report.");
        await ArtifactWorld.ShowPage(t);
        var (text, error) = await t.Call("cowork_file_card", new { source = "artifact-1-v1", topics = new[] { "Tax" }, facts = new[] { "Three tax APIs were compared." } });
        Assert.False(error, text);
        return (t, t.W.App.Sql().ExecuteScalar<string>("SELECT card_id FROM filing_queue WHERE kind='artifact'")!);
    }

    [Fact]
    public async Task Redaction_OfTheArtifactVersionAFiledCardIsAbout_WithdrawsTheCard()
    {
        var (t, card) = await AnArtifactFiled();
        await using var _ = t;

        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = 1 })).EnsureSuccessStatusCode();
        await t.W.App.UntilRecorded("CardWithdrawn");

        var withdrawn = t.W.App.Events("CardWithdrawn").Single();
        Assert.Equal((card, "artifact redacted"), (withdrawn.Str("cardId"), withdrawn.Str("why")));
    }

    [Fact]
    public async Task FilingQueue_ACardWithdrawnBecauseItsArtifactWasRedacted_DoesntWaitAgain()
    {
        var (t, _) = await AnArtifactFiled();
        await using var _t = t;

        (await t.W.Alex.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version = 1 })).EnsureSuccessStatusCode();
        await t.W.App.UntilRecorded("CardWithdrawn");

        Assert.DoesNotContain("artifact-1", t.W.Waiting());
    }

    [Fact]
    public async Task ConfirmCard_OfADraftWhoseFactsWereFlagged_TakesTheFlagsOff()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        await using var librarian = await k.W.TheLibrarianAtWork();
        clock.Pass(TimeSpan.FromDays(184));
        k.W.App.Services.GetRequiredService<FlagStaleFacts>().FlagWhatIsStale();
        clock.Pass(-TimeSpan.FromDays(184));

        await librarian.Call("cowork_confirm_card", new { card = k.CardId });

        var card = await k.CardAs(k.W.Rosa);
        Assert.All(card!.Value.GetProperty("facts").EnumerateArray(), f => Assert.False(f.GetProperty("flagged").GetBoolean()));
    }

    [Fact]
    public async Task FlagStaleFacts_LeavesAReplacedFactUnflagged()
    {
        var clock = new MovableClock();
        await using var k = await PricingCard.Resolved(clock);
        await using var librarian = await k.W.TheLibrarianAtWork();
        var later = await k.W.PeopleSettle(title: "Packaging v4");
        await librarian.Call("cowork_file_card", new { source = $"thread-{later}", topics = new[] { "Pricing" },
            facts = new[] { new { text = "Team is €14 a seat.", replaces = new[] { k.PriceFact } } } });
        clock.Pass(TimeSpan.FromDays(184));

        k.W.App.Services.GetRequiredService<FlagStaleFacts>().FlagWhatIsStale();
        clock.Pass(-TimeSpan.FromDays(184));

        Assert.DoesNotContain(k.PriceFact, k.W.App.Events("FactFlagged").Select(e => e.Str("factId")));
    }
}
