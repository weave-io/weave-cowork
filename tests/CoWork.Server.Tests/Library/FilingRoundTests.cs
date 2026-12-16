using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Library;

/// <summary>Filing rounds (docs/build/library.md, decided 16 December 2026): every hour, one round per audience with sources waiting and none open.
/// The project's public channels share a round in its library channel; each private channel the librarian is in gets its own, in that channel. A
/// round files only its own audience's sources, and nobody starts its thread, so the project's leads answer for the librarian there.</summary>
public class FilingRoundTests
{
    [Fact]
    public async Task FilingRound_ForSourcesFromPublicChannels_IsInTheProjectsLibraryChannel()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle();

        await w.FilingRounds();
        await using var round = await w.NextRound();

        Assert.Equal("library", w.WhereTheRoundIs(round.Thread).Kind);
    }

    [Fact]
    public async Task FilingRound_ForAPrivateChannelTheLibrarianIsIn_IsInThatChannel()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var leads = await w.PrivateLeadsWithTheResearcher();
        await w.PeopleSettle(channel: leads);

        await w.FilingRounds();
        await using var round = await w.NextRound();

        Assert.Equal(leads, w.WhereTheRoundIs(round.Thread).ChannelId);
    }

    [Fact]
    public async Task FilingRound_ForAPrivateChannelTheLibrarianIsntIn_DoesntStart()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(channel: await w.PrivateLeadsWithRosa());

        Assert.Equal(0, await w.FilingRounds());
    }

    [Fact]
    public async Task FilingRound_WithNothingWaiting_DoesntStart()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();

        Assert.Equal(0, await w.FilingRounds());
    }

    [Fact]
    public async Task FilingRound_WhileOneIsOpen_DoesntStartAnotherAnHourLater()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging for launch");
        await w.FilingRounds();
        await using var round = await w.NextRound();
        await w.PeopleSettle(title: "Packaging v3 sign-off");

        Assert.Equal(0, await w.FilingRounds(Db.Now() + 2 * 3600_000));
    }

    [Fact]
    public async Task FilingRound_AnHourAfterTheLastOneEnded_StartsAgainForWhatWaits()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging for launch");
        await w.FilingRounds();
        await using var round = await w.NextRound();
        await round.Box.End();
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM filing_rounds WHERE ended_at IS NOT NULL") == 1, "the round to end");

        Assert.Equal(1, await w.FilingRounds(Db.Now() + 2 * 3600_000));
    }

    [Fact]
    public async Task FilingRound_InAPublicAndAPrivateAudience_StartsOneForEach()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging v3 sign-off");
        await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());

        Assert.Equal(2, await w.FilingRounds());
    }

    [Fact]
    public async Task AnAskInAFilingRound_IsAnsweredByAProjectLeadAtOnce()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle();
        await w.FilingRounds();
        await using var round = await w.NextRound();
        await round.Box.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(round.Thread, "r1", "read the thread", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        var ask = w.App.Sql().ExecuteScalar<long>("SELECT MAX(id) FROM posts WHERE kind='ask'");

        var answered = await w.Alex.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "allow" });

        Assert.Equal(System.Net.HttpStatusCode.OK, answered.StatusCode);
    }

    [Fact]
    public async Task FilingRound_ReachesTheLibrarianFromTheLibrary()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle();

        await w.FilingRounds();
        await using var round = await w.NextRound();

        Assert.StartsWith("<cowork-message from=\"library\" name=\"Checkout app's library\"", round.First!.Text);
    }

    [Fact]
    public async Task FilingQueueTool_InAPublicRound_ListsOnlyItsOwnSources()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");
        var budget = await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());
        await w.FilingRounds();
        await using var first = await w.NextRound();
        await using var second = await w.NextRound();
        var publicRound = w.WhereTheRoundIs(first.Thread).Kind == "library" ? first : second;

        var (queue, _) = await publicRound.Call("cowork_filing_queue", new { });

        Assert.Equal((true, false), (queue.Contains($"- thread-{signOff}:"), queue.Contains($"thread-{budget}")));
    }

    [Fact]
    public async Task FileCard_InAPublicRound_ForAPrivateChannelsSource_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging v3 sign-off");
        var budget = await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());
        await w.FilingRounds();
        await using var first = await w.NextRound();
        await using var second = await w.NextRound();
        var publicRound = w.WhereTheRoundIs(first.Thread).Kind == "library" ? first : second;

        var (text, error) = await publicRound.Call("cowork_file_card", new { source = $"thread-{budget}", topics = new[] { "Budgets" }, facts = new[] { "The budget is 40k." } });

        Assert.Equal(($"thread-{budget} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.", true), (text, error));
    }

    [Fact]
    public async Task FileCard_InAPrivateChannelsRound_ForAPublicSource_IsRefusedForAnotherRound()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");
        await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());
        await w.FilingRounds();
        await using var first = await w.NextRound();
        await using var second = await w.NextRound();
        var leadsRound = w.WhereTheRoundIs(first.Thread).Kind == "library" ? second : first;

        var (text, error) = await leadsRound.Call("cowork_file_card", new { source = $"thread-{signOff}", topics = new[] { "Pricing" }, facts = new[] { "€12 a seat." } });

        Assert.Equal(($"thread-{signOff} isn't this filing round's: a round files only what waits for its own audience. Another round files it.", true), (text, error));
    }

    [Fact]
    public async Task ReadChannel_InAPublicRound_ReadsThatRoundsSource()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        var signOff = await w.PeopleSettle(title: "Packaging v3 sign-off");
        await w.FilingRounds();
        await using var round = await w.NextRound();

        var (text, error) = await round.Call("cowork_read_channel", new { threadId = signOff });

        Assert.Equal((false, true), (error, text.Contains("Packaging v3 sign-off: Team goes to €12")));
    }

    [Fact]
    public async Task ReadChannel_InAPublicRound_ForAPrivateChannelsThread_IsRefused()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging v3 sign-off");
        var budget = await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());
        await w.FilingRounds();
        await using var first = await w.NextRound();
        await using var second = await w.NextRound();
        var publicRound = w.WhereTheRoundIs(first.Thread).Kind == "library" ? first : second;

        var (_, error) = await publicRound.Call("cowork_read_channel", new { threadId = budget });

        Assert.True(error);
    }

    [Fact]
    public async Task FilingTab_ShowsAContributorThePublicRoundButNotAPrivateOneTheyArentIn()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle(title: "Packaging v3 sign-off");
        await w.PeopleSettle(title: "Leads' budget", channel: await w.PrivateLeadsWithTheResearcher());
        await w.FilingRounds();

        var rounds = (await w.Sam.FilingTab(w.ProjectId)).GetProperty("rounds");

        Assert.Equal(["public"], rounds.EnumerateArray().Select(r => r.GetProperty("audience").GetString()));
    }

    [Fact]
    public async Task Bootstrap_AfterTheFirstRound_NamesTheLibraryAsTheAuthorOfItsOpening()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle();
        await w.FilingRounds();

        var bootstrap = await w.Sam.Http.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/bootstrap");

        Assert.Equal(["Checkout app's library"], bootstrap.GetProperty("libraryAuthors").EnumerateArray().Select(l => l.GetProperty("name").GetString()));
    }

    [Fact]
    public async Task ProjectChannels_LeaveOutTheLibraryChannel()
    {
        await using var w = await FilingWorld.CheckoutAppWithItsLibraryOn();
        await w.PeopleSettle();
        await w.FilingRounds();

        var project = await w.Rosa.Http.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/projects/{w.ProjectId}");

        Assert.Equal(["checkout-app"], project.GetProperty("channels").EnumerateArray().Select(c => c.GetProperty("name").GetString()));
    }
}
