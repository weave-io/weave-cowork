using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Library;

/// <summary>Topic facts (docs/build/library.md, slices 4 and 5): a topic's facts in force, newest first, and under each what it replaced, from the
/// cards the reader may see; for people on the topic page and for any agent through cowork_topic_facts.</summary>
public class TopicFactsTests
{
    /// <summary>"Packaging for launch" filed with €10; then fixer's draft "Price change" says €12, and the librarian confirms it as replacing €10.</summary>
    static async Task<(TeamAgentWorld W, ResearcherThread Librarian, ResearcherThread Writer, string Old, string New)> TwelveReplacesTen()
    {
        var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        var librarian = await w.TheLibrarianAtWork();
        var old = w.FactsOf(await librarian.FilesTheOldPrice(launch))[0];
        var (card, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing and packaging" }, facts = new[] { new { text = "Team plan is €12 a seat a month.", holdsFrom = "2027-02-01" } } });
        var twelve = w.FactsOf(card)[0];
        var (text, error) = await librarian.Call("cowork_confirm_card", new { card, replaces = new[] { new { fact = twelve, replaces = old } } });
        Assert.False(error, text);
        await w.App.SettleViews();
        return (w, librarian, writer, old, twelve);
    }

    [Fact]
    public async Task TopicFacts_AFactReplaced_LeavesTheFactsInForce()
    {
        var (w, librarian, writer, _, twelve) = await TwelveReplacesTen();
        await using var _l = librarian; await using var _w = writer;

        var facts = await w.Rosa.TopicFacts(w.ProjectId, "Pricing and packaging");

        Assert.Equal([twelve], facts.GetProperty("inForce").EnumerateArray().Select(f => f.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task TopicFacts_AFactReplaced_ShowsUnderWhatReplacedIt()
    {
        var (w, librarian, writer, old, _) = await TwelveReplacesTen();
        await using var _l = librarian; await using var _w = writer;

        var facts = await w.Rosa.TopicFacts(w.ProjectId, "Pricing and packaging");

        Assert.Equal([old], facts.GetProperty("inForce")[0].GetProperty("replaced").EnumerateArray().Select(f => f.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task TopicFacts_AReplacedFactWhoseReplacementSomeoneCantSee_IsEarlier()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var old = w.FactsOf(await librarian.FilesTheOldPrice(launch))[0];
        var leads = await w.PrivateLeadsWithRosa();
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.ResearcherId}", null)).EnsureSuccessStatusCode();
        var secret = await w.PeopleSettle(title: "Leads' price", channel: leads);
        await librarian.Call("cowork_file_card", new { source = $"thread-{secret}", topics = new[] { "Pricing and packaging" }, facts = new[] { new { text = "€12 a seat.", replaces = new[] { old } } } });
        await w.App.SettleViews();

        var facts = await w.Sam.TopicFacts(w.ProjectId, "Pricing and packaging");

        Assert.Equal((0, old), (facts.GetProperty("inForce").GetArrayLength(), facts.GetProperty("earlier")[0].GetProperty("id").GetString()));
    }

    [Fact]
    public async Task TopicFactsTool_SaysWhatTheLatestReplacedAndWhereItWasDecided()
    {
        var (w, librarian, writer, old, twelve) = await TwelveReplacesTen();
        await using var _l = librarian; await using var _w = writer;

        var (text, _) = await librarian.Call("cowork_topic_facts", new { topic = "pricing and packaging" });

        Assert.Matches($"^Pricing and packaging in Checkout app's library: 1 fact in force, newest first\\. Cite the posts you quote as \\[post <id>\\]\\.\n"
            + $"- {twelve} \\(holds from 2027-02-01\\): Team plan is €12 a seat a month\\. Decided \\d+ \\w+ \\d{{4}} in “Price change” \\(thread {writer.Thread} in #checkout-app\\); card card-[0-9a-f]{{10}}, drafted by writer, confirmed\\.\n"
            + $"  - it replaced {old} \\(holds from 2026-06-14\\): Team plan is €10 a seat a month\\. Decided \\d+ \\w+ \\d{{4}} in “Packaging for launch[^”]*” \\(thread \\d+ in #checkout-app\\); card card-[0-9a-f]{{10}}, filed by researcher; replaced on \\d+ \\w+ \\d{{4}}\\.\n" + Regex.Escape(Mcp.MentionHow) + "$", text);
    }

    [Fact]
    public async Task TopicFactsTool_ForATopicWithNoCardsTheAgentSees_SaysSo()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, _) = await librarian.Call("cowork_topic_facts", new { topic = "Refunds" });

        Assert.Equal("No cards under the topic Refunds in what researcher may see. Try cowork_catalogue_search with other words.", text);
    }

    [Fact]
    public async Task Catalogue_RebuiltAfterFilingConfirmingAndMerging_IsTheSameCatalogue()
    {
        var (w, librarian, writer, _, _) = await TwelveReplacesTen();
        await using var _l = librarian; await using var _w = writer;
        await librarian.Call("cowork_topics", new { action = "merge", topics = new[] { "Pricing and packaging" }, into = "Pricing" });
        await w.App.SettleViews();
        var before = w.App.CatalogueRows();

        await w.App.Services.GetRequiredService<ProjectionRunner>().RebuildAsync("catalogue");

        Assert.Equal(before, w.App.CatalogueRows());
    }
}
