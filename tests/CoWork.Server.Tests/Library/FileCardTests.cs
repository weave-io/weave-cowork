using Dapper;

namespace CoWork.Server.Tests.Library;

/// <summary>File card and Skip source (docs/build/library.md, slices 4 and 5): the librarian files a card for a source in the queue, with what
/// its facts replace, or skips a source with nothing lasting in it; either way the source leaves the queue, once.</summary>
public class FileCardTests
{
    [Fact]
    public async Task FileCard_ForAWaitingSource_EmptiesTheQueue()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.FilesTheOldPrice(thread);

        Assert.Empty(w.Waiting());
    }

    [Fact]
    public async Task FileCard_ForAWaitingSource_SaysWhatItFiled()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, _) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing and packaging" }, facts = new[] { "Team plan is €12 a seat a month." } });

        Assert.Matches($"^Filed card-[0-9a-f]{{10}} for thread-{thread} in Checkout app's library under Pricing and packaging, with 1 fact\\. No fact replaces another\\. New topic in Checkout app: Pricing and packaging\\.$", text);
    }

    [Fact]
    public async Task FileCard_ThatReplacesAnOlderFact_RecordsFactReplaced()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var old = w.FactsOf(await librarian.FilesTheOldPrice(launch))[0];
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");

        await librarian.Call("cowork_file_card", new { source = $"thread-{signOff}", topics = new[] { "pricing and packaging" },
            facts = new[] { new { text = "Team plan is €12 a seat a month.", holdsFrom = "2027-02-01", replaces = new[] { old } } } });

        var replaced = w.App.Sql().Query<string>("SELECT json_extract(data,'$.replaces') FROM events WHERE type='FactReplaced'").ToList();
        Assert.Equal([old], replaced);
    }

    [Fact]
    public async Task FileCard_UnderATopicInAnotherCase_UsesTheProjectsName()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        await librarian.FilesTheOldPrice(launch);
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");

        await librarian.Call("cowork_file_card", new { source = $"thread-{signOff}", topics = new[] { "PRICING and packaging" }, facts = new[] { "Team plan is €12 a seat a month." } });
        await w.App.SettleViews();

        Assert.Equal([("Pricing and packaging", 2)], await w.Rosa.LibraryTopics(w.ProjectId));
    }

    [Fact]
    public async Task FileCard_ReplacingAFactReplacedAlready_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var launch = await w.PeopleSettle(title: "Packaging for launch");
        await using var librarian = await w.TheLibrarianAtWork();
        var old = w.FactsOf(await librarian.FilesTheOldPrice(launch))[0];
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");
        await librarian.Call("cowork_file_card", new { source = $"thread-{signOff}", topics = new[] { "Pricing and packaging" }, facts = new[] { new { text = "€12 a seat.", replaces = new[] { old } } } });
        var newer = w.App.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.factId') FROM events WHERE type='FactReplaced'");
        var later = await w.PeopleSettle(title: "Packaging v4");

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{later}", topics = new[] { "Pricing and packaging" }, facts = new[] { new { text = "€14 a seat.", replaces = new[] { old } } } });

        Assert.True(error);
        Assert.Equal($"{old} was replaced already, by {newer}: if this fact replaces that one, link it to {newer}.", text);
    }

    [Fact]
    public async Task FileCard_ForASourceFiledAlready_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();
        var card = await librarian.FilesTheOldPrice(thread);

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.True(error);
        Assert.Equal($"thread-{thread} was filed already ({card}): a source is filed once.", text);
    }

    [Fact]
    public async Task FileCard_ForASourceAnAgentDrafted_IsRefusedForConfirmCard()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{writer.Thread}", topics = new[] { "Upgrades" }, facts = new[] { "The button says Move to Team." } });

        Assert.True(error);
        Assert.Equal($"thread-{writer.Thread} has a card an agent drafted, {card}: confirm it with cowork_confirm_card instead.", text);
    }

    [Fact]
    public async Task FileCard_ForASourceInAChannelTheLibrarianIsntIn_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle(channel: await w.PrivateLeadsWithRosa());
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.True(error);
        Assert.Equal($"thread-{thread} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.", text);
    }

    [Fact]
    public async Task FileCard_ForASourceInAPrivateChannelSomeoneWhoReadsTheThreadDoesntSee_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle(channel: await w.PrivateLeadsWithTheResearcher());
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.True(error);
        Assert.Equal($"thread-{thread} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.", text);
    }

    [Fact]
    public async Task FileCard_InAThreadOnlyThePrivateChannelsPeopleRead_FilesItsSource()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        var thread = await w.PeopleSettle(channel: w.WhereTheRoundIs(leads.Thread).ChannelId);

        await leads.FilesTheOldPrice(thread);

        Assert.Empty(w.Waiting());
    }

    [Fact]
    public async Task FileCard_ReplacingAFactFromAPrivateChannelSomeoneWhoReadsTheThreadDoesntSee_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await using var leads = await w.ThreadInPrivateLeads();
        var secret = await w.PeopleSettle(title: "Packaging for launch", channel: w.WhereTheRoundIs(leads.Thread).ChannelId);
        var old = w.FactsOf(await leads.FilesTheOldPrice(secret))[0];
        var signOff = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{signOff}", topics = new[] { "Pricing and packaging" },
            facts = new[] { new { text = "Team plan is €12 a seat a month.", replaces = new[] { old } } } });

        Assert.True(error);
        Assert.Equal($"There's no fact {old} in this library that you may see: search the catalogue (cowork_catalogue_search, cowork_topic_facts) for the fact's id.", text);
    }

    [Fact]
    public async Task SkipSource_ForASourceInAPrivateChannelSomeoneWhoReadsTheThreadDoesntSee_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle(channel: await w.PrivateLeadsWithTheResearcher());
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_skip_source", new { source = $"thread-{thread}", why = "Only small talk." });

        Assert.True(error);
        Assert.Equal($"thread-{thread} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.", text);
    }

    [Fact]
    public async Task SkipSource_ForAWaitingSource_EmptiesTheQueue()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var thread = await w.PeopleSettle();
        await using var librarian = await w.TheLibrarianAtWork();

        await librarian.Call("cowork_skip_source", new { source = $"thread-{thread}", why = "Only small talk." });

        Assert.Empty(w.Waiting());
    }

    [Fact]
    public async Task SkipSource_ForADraft_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var (card, writer) = await w.WriterDrafts(CardWorld.UpgradeCopy());
        await using var _ = writer;
        await using var librarian = await w.TheLibrarianAtWork();

        var (text, error) = await librarian.Call("cowork_skip_source", new { source = $"thread-{writer.Thread}", why = "Nothing lasting." });

        Assert.True(error);
        Assert.Equal($"thread-{writer.Thread} has a card an agent drafted, {card}: confirm it with cowork_confirm_card instead.", text);
    }
}
