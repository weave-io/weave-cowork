namespace CoWork.Server.Tests.Library;

/// <summary>A project's topics (docs/build/library.md, slices 4 and 5): the librarian adds, renames and merges them, their cards move with them,
/// and the project's leads see each change on the Filing tab.</summary>
public class TopicTests
{
    [Fact]
    public async Task MergeTopics_MovesTheirCardsUnderTheOneTheyWentInto()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing" }, facts = new[] { "Team plan is €12 a seat a month." } });
        await using var _ = writer;
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.FilesTheOldPrice(launch);

        await librarian.Call("cowork_topics", new { action = "merge", topics = new[] { "pricing" }, into = "Pricing and packaging" });
        await w.App.SettleViews();

        Assert.Equal([("Pricing and packaging", 2)], await w.Rosa.LibraryTopics(w.ProjectId));
    }

    [Fact]
    public async Task MergeTopics_MakesTheCardsFoundUnderTheOneTheyWentInto()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, writer) = await w.WriterDrafts(new { topics = new[] { "Pricing" }, facts = new[] { "Team plan is €12 a seat a month." } }, title: "Price change");
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.Call("cowork_topics", new { action = "add", topic = "Pricing and packaging" });

        await librarian.Call("cowork_topics", new { action = "merge", topics = new[] { "Pricing" }, into = "Pricing and packaging" });
        var (found, _) = await librarian.CatalogueSearch(new { query = "packaging" });

        Assert.StartsWith("1 card for \"packaging\":", found);
    }

    [Fact]
    public async Task RenameTopic_MovesItsCardsUnderTheNewName()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_topics", new { action = "rename", topic = "upgrades", to = "Upgrades and upsell" });
        await w.App.SettleViews();

        Assert.Equal([("Upgrades and upsell", 1)], await w.Rosa.LibraryTopics(w.ProjectId));
    }

    [Fact]
    public async Task RenameTopic_ToATopicTheProjectHas_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (_, writer) = await w.WriterDrafts(new { topics = new[] { "Upgrades", "Upsell" }, facts = new[] { "The button says Move to Team." } });
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_topics", new { action = "rename", topic = "Upsell", to = "UPGRADES" });

        Assert.Equal(("Checkout app has the topic Upgrades already: merge Upsell into it instead.", true), (text, error));
    }

    [Fact]
    public async Task AddTopic_TheProjectHasInAnotherCase_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.Call("cowork_topics", new { action = "add", topic = "Trials" });

        var (text, error) = await librarian.Call("cowork_topics", new { action = "add", topic = "trials" });

        Assert.Equal(("Checkout app has the topic Trials already.", true), (text, error));
    }

    [Fact]
    public async Task TopicsList_ShowsATopicTheLibrarianAddedThatHasNoCards()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.Call("cowork_topics", new { action = "add", topic = "Trials" });

        var (text, _) = await librarian.Call("cowork_topics", new { });

        Assert.Equal("Checkout app's topics: Trials (0 cards).", text);
    }

    [Fact]
    public async Task TopicChanges_OnTheFilingTab_AreSeenByALead()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_topics", new { action = "add", topic = "Trials" });

        var change = (await w.Alex.FilingTab(w.ProjectId)).GetProperty("topicChanges")[0];
        Assert.Equal(("added", "Trials", "researcher"), (change.GetProperty("kind").GetString(), change.GetProperty("topics")[0].GetString(), change.GetProperty("by").GetString()));
    }

    [Fact]
    public async Task TopicChanges_OnTheFilingTab_ArentShownToAContributor()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_topics", new { action = "add", topic = "Trials" });

        Assert.Equal(System.Text.Json.JsonValueKind.Null, (await w.Sam.FilingTab(w.ProjectId)).GetProperty("topicChanges").ValueKind);
    }
}
