using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Search: the full-text index of posts and threads, the query's filters, what a person may see, and rebuilding the index.</summary>
public class SearchTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long CheckoutApp, long Leads, FakeRunner Reviewer, long Root) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); App.Dispose(); }
    }

    /// <summary>Lumen Labs with Alex (admin) and Rosa: in #checkout-app, Rosa's plain post and a thread where reviewer (Alex's personal agent)
    /// answers Alex in three segments and Rosa replies; in #leads (private, Rosa isn't in it), Alex's post about the refund budget.</summary>
    static async Task<World> LumenLabs()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        var leads = await alex.Channel("leads", priv: true);
        var reviewer = await FakeRunner.Enrol(app, alex, "reviewer");
        (await alex.Http.PutAsync($"/api/channels/{ch}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();

        await rosa.Post(ch, "Finance wants partial refunds by January.");
        var root = (await alex.Post(ch, "@reviewer why is the cart total off by a cent?")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        await reviewer.Say(root, "roundTax rounds each line ");          // the first words are stored at once …
        await reviewer.Say(root, "before summing, so a refund ");        // … the rest arrive as later segments of the same answer
        await reviewer.Say(root, "drifts by a cent.");
        await reviewer.End(root);
        await rosa.Post(ch, "Do we round half-up or half-even on refunds?", root);
        await alex.Post(leads, "Rounding of the refund budget: keep this between us.");
        return new World(app, alex, rosa, ch, leads, reviewer, root);
    }

    /// <summary><see cref="LumenLabs"/>, and Rosa's alert in #checkout-alerts.</summary>
    static async Task<(World W, long CheckoutAlerts)> LumenLabsWithCheckoutAlerts()
    {
        var w = await LumenLabs();
        var alerts = await w.Alex.Channel("checkout-alerts");
        await w.Rosa.Post(alerts, "Refund alert: rounding job failed.");
        return (w, alerts);
    }

    /// <summary><see cref="LumenLabs"/>, with a redacted post, a deleted post and a deleted channel that had a post in it, all caught up.</summary>
    static async Task<World> LumenLabsWithRedactedAndDeletedPosts()
    {
        var w = await LumenLabs();
        await w.Rosa.Post(w.CheckoutApp, "Tallyrate rounds half-even per invoice.");
        var redacted = (await w.Rosa.Post(w.CheckoutApp, "temporary rounding note")).GetProperty("id").GetInt64();
        (await w.Rosa.Http.PostAsync($"/api/posts/{redacted}/redact", null)).EnsureSuccessStatusCode();
        var deleted = (await w.Rosa.Post(w.CheckoutApp, "another rounding note")).GetProperty("id").GetInt64();
        (await w.Rosa.Http.DeleteAsync($"/api/posts/{deleted}")).EnsureSuccessStatusCode();
        var gone = await w.Alex.Channel("old-refunds");
        await w.Alex.Post(gone, "rounding in a channel that goes");
        (await w.Alex.Http.DeleteAsync($"/api/channels/{gone}")).EnsureSuccessStatusCode();
        await w.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        return w;
    }

    static async Task Posts(Person who, long channel, params string[] bodies)
    {
        foreach (var body in bodies) await who.Post(channel, body);
    }

    static Task<JsonElement> Find(Person p, string q, string extra = "") =>
        p.Http.GetFromJsonAsync<JsonElement>($"/api/search?q={Uri.EscapeDataString(q)}{extra}");
    static JsonElement[] Messages(JsonElement r) => r.GetProperty("messages").GetProperty("items").EnumerateArray().ToArray();
    static JsonElement[] Threads(JsonElement r) => r.GetProperty("threads").GetProperty("items").EnumerateArray().ToArray();
    static int Total(JsonElement r) => r.GetProperty("messages").GetProperty("total").GetInt32();
    static string Plain(string snippet) => snippet.Replace("\u0002", "").Replace("\u0003", "");
    static string[] Texts(JsonElement r) => Messages(r).Select(m => Plain(m.GetProperty("snippet").GetString()!)).ToArray();
    static JsonElement ReviewersAnswer(JsonElement r) => Messages(r).First(m => Plain(m.GetProperty("snippet").GetString()!).StartsWith("roundTax"));

    /// <summary>Every row of the search index, as text.</summary>
    static string IndexRows(TestApp app)
    {
        using var c = app.Sql();
        return string.Join("\n", c.Query("SELECT d.*, f.title, f.body FROM search_docs d LEFT JOIN search_fts f ON f.rowid=d.id ORDER BY d.id").Select(r => JsonSerializer.Serialize((IDictionary<string, object>)r)));
    }

    // what a search finds

    [Fact]
    public async Task Search_ForWordsInAThread_FindsTheThreadOnce()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund rounding");

        Assert.Equal(w.Root, Assert.Single(Threads(r)).GetProperty("rootId").GetInt64());
    }

    [Fact]
    public async Task Search_FindingAThread_SaysItsChannelItsReplyCountAndTheAgentsInIt()
    {
        await using var w = await LumenLabs();

        var t = Threads(await Find(w.Rosa, "refund rounding"))[0];

        Assert.Equal("checkout-app", t.GetProperty("channelName").GetString());
        Assert.Equal(2, t.GetProperty("replyCount").GetInt32());
        Assert.Equal(new[] { "reviewer" }, t.GetProperty("agents").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public async Task Search_FindingAThread_CountsTheMatchesInsideIt()
    {
        await using var w = await LumenLabs();

        var t = Threads(await Find(w.Rosa, "refund rounding"))[0];

        Assert.Equal(2, t.GetProperty("matches").GetInt32());
    }

    [Fact]
    public async Task Search_FindingAThreadNobodyNamed_TitlesItByItsOpeningPost()
    {
        await using var w = await LumenLabs();

        var t = Threads(await Find(w.Rosa, "refund rounding"))[0];

        Assert.Contains("cart total", t.GetProperty("title").GetString());
    }

    /// <summary>An agent's answer is one document, however many segments it streamed in.</summary>
    [Fact]
    public async Task Search_ForWordsFromDifferentSegmentsOfAnAgentsAnswer_FindsTheWholeAnswer()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund rounding");

        Assert.Contains(Texts(r), s => s.Contains("roundTax rounds each line before summing, so a refund drifts"));
    }

    /// <summary>"round" in the reply matches "rounding".</summary>
    [Fact]
    public async Task Search_ForAWord_FindsRepliesWithAnotherFormOfIt()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund rounding");

        Assert.Contains(Texts(r), s => s.Contains("half-even on refunds"));
    }

    [Fact]
    public async Task Search_ForTwoWords_CountsTheMessagesWithBoth()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund rounding");

        Assert.Equal(2, Total(r));
    }

    /// <summary>"partial refunds" has no form of "rounding".</summary>
    [Fact]
    public async Task Search_ForTwoWords_LeavesOutMessagesWithOnlyOne()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund rounding");

        Assert.DoesNotContain(Texts(r), s => s.Contains("partial refunds"));
    }

    [Fact]
    public async Task Search_FindingAnAgentsAnswer_SaysWhichThreadItIsIn()
    {
        await using var w = await LumenLabs();

        var answer = ReviewersAnswer(await Find(w.Rosa, "refund rounding"));

        Assert.Equal(w.Root, answer.GetProperty("threadId").GetInt64());
    }

    [Fact]
    public async Task Search_FindingAMessage_MarksTheMatchingWords()
    {
        await using var w = await LumenLabs();

        var answer = ReviewersAnswer(await Find(w.Rosa, "refund rounding"));

        Assert.Contains("\u0002rounds\u0003", answer.GetProperty("snippet").GetString());
        Assert.Contains("\u0002refund\u0003", answer.GetProperty("snippet").GetString());
    }

    [Fact]
    public async Task Search_FindingAnAgentsAnswer_SaysTheAgentWroteIt()
    {
        await using var w = await LumenLabs();

        var answer = ReviewersAnswer(await Find(w.Rosa, "refund rounding"));

        Assert.Equal(w.Reviewer.AgentId, answer.GetProperty("authorId").GetInt64());
    }

    /// <summary>"rounds" finds "Rounding".</summary>
    [Fact]
    public async Task Search_ForAnInflectedWord_FindsOtherFormsOfIt()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Alex, "rounds budget");

        Assert.Contains("Rounding", Texts(r).Single());
    }

    [Fact]
    public async Task Search_WhileTyping_TakesTheLastWordAsTheStartOfAWord()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "refund roun");

        Assert.Single(Threads(r));
    }

    [Fact]
    public async Task Search_ForWhatWasJustWritten_FindsItAtOnce()
    {
        await using var w = await LumenLabs();
        await w.Rosa.Post(w.CheckoutApp, "Tallyrate rounds half-even per invoice.");

        var r = await Find(w.Rosa, "tallyrate");          // no wait: the query brings the index to the head first

        Assert.Single(Messages(r));
    }

    [Fact]
    public async Task Search_ForAQuotedPhrase_FindsIt()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "\"half-even on refunds\"");

        Assert.Single(Messages(r));
    }

    /// <summary>Search syntax typed in the box is just words: it never breaks the query.</summary>
    [Theory]
    [InlineData("refund\" OR NEAR(")]
    [InlineData("*")]
    [InlineData("a:b c\"")]
    [InlineData("\"half even\"")]
    [InlineData("refund -rounding")]
    [InlineData("(")]
    public async Task Search_WithSearchEngineSyntax_Answers(string q)
    {
        await using var w = await LumenLabs();

        var r = await w.Rosa.Http.GetAsync($"/api/search?q={Uri.EscapeDataString(q)}");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Search_WithNothingTyped_SaysItIsEmpty()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "  ");

        Assert.True(r.GetProperty("empty").GetBoolean());
    }

    [Fact]
    public async Task Search_WithoutASignIn_IsRefused()
    {
        await using var w = await LumenLabs();

        var r = await w.App.CreateClient().GetAsync("/api/search?q=refund");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    // what a person may see

    [Fact]
    public async Task Search_BySomeoneOutsideAPrivateChannel_NeverFindsItsPosts()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "rounding");

        Assert.DoesNotContain(Texts(r), s => s.Contains("between us"));
    }

    [Fact]
    public async Task Search_BySomeoneOutsideAPrivateChannel_ForWordsOnlyInIt_FindsNothing()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "budget");

        Assert.Empty(Messages(r));
    }

    [Fact]
    public async Task Search_InAPrivateChannelSheIsNotIn_FindsNothing()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "rounding in:#leads");

        Assert.Empty(Messages(r));
    }

    [Fact]
    public async Task Search_FromAnAuthor_LeavesOutPrivateChannelsSheIsNotIn()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Rosa, "from:@alex");

        Assert.DoesNotContain(Messages(r), m => m.GetProperty("channelId").GetInt64() == w.Leads);
    }

    [Fact]
    public async Task Search_ByAMemberOfAPrivateChannel_FindsItsPosts()
    {
        await using var w = await LumenLabs();

        var r = await Find(w.Alex, "rounding");

        Assert.Contains(Texts(r), s => s.Contains("between us"));
    }

    /// <summary>The same words: Rosa's count leaves out the post in #leads that Alex's has.</summary>
    [Fact]
    public async Task Search_CountsOnlyThePostsThePersonMaySee()
    {
        await using var w = await LumenLabs();

        var (rosas, alexs) = (await Find(w.Rosa, "rounding"), await Find(w.Alex, "rounding"));

        Assert.Equal((2, 3), (Total(rosas), Total(alexs)));
    }

    [Fact]
    public async Task Search_AfterSheIsAddedToAPrivateChannel_FindsItsPosts()
    {
        await using var w = await LumenLabs();
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();

        var r = await Find(w.Rosa, "budget");

        Assert.Single(Messages(r));
    }

    [Fact]
    public async Task Search_AfterSheIsRemovedFromAPrivateChannel_NoLongerFindsItsPosts()
    {
        await using var w = await LumenLabs();
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();
        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.Leads}/members/{w.Rosa.Id}")).EnsureSuccessStatusCode();

        var r = await Find(w.Rosa, "budget");

        Assert.Empty(Messages(r));
    }

    // paging is over what she may see

    static async Task<World> LumenLabsWithRoundingNotes()
    {
        var w = await LumenLabs();
        await Posts(w.Alex, w.Leads, "secret rounding note 0", "secret rounding note 1", "secret rounding note 2", "secret rounding note 3", "secret rounding note 4");
        await Posts(w.Rosa, w.CheckoutApp, "public rounding note 0", "public rounding note 1", "public rounding note 2");
        return w;
    }

    [Fact]
    public async Task Search_APage_CountsEveryPostThePersonMaySee()
    {
        await using var w = await LumenLabsWithRoundingNotes();

        var page = await Find(w.Rosa, "rounding note", "&limit=2");

        Assert.Equal(3, Total(page));
    }

    [Fact]
    public async Task Search_APage_ReturnsAtMostTheLimit()
    {
        await using var w = await LumenLabsWithRoundingNotes();

        var page = await Find(w.Rosa, "rounding note", "&limit=2");

        Assert.Equal(2, Messages(page).Length);
    }

    [Fact]
    public async Task Search_APageFromAnOffset_ReturnsTheRestThePersonMaySee()
    {
        await using var w = await LumenLabsWithRoundingNotes();

        var page = await Find(w.Rosa, "rounding note", "&limit=2&offset=2");

        Assert.Single(Messages(page));
    }

    // redacted and deleted posts are found by nothing they used to say

    [Fact]
    public async Task Search_ForARedactedPostsWords_FindsNothing()
    {
        await using var w = await LumenLabs();
        var p = (await w.Rosa.Post(w.CheckoutApp, "The coupon code is LUMEN-SPRING")).GetProperty("id").GetInt64();

        (await w.Rosa.Http.PostAsync($"/api/posts/{p}/redact", null)).EnsureSuccessStatusCode();

        Assert.Empty(Messages(await Find(w.Rosa, "coupon")));
        Assert.Empty(Messages(await Find(w.Alex, "LUMEN-SPRING")));
    }

    [Fact]
    public async Task Search_ForRedacted_DoesNotFindARedactedPost()
    {
        await using var w = await LumenLabs();
        var p = (await w.Rosa.Post(w.CheckoutApp, "The coupon code is LUMEN-SPRING")).GetProperty("id").GetInt64();

        (await w.Rosa.Http.PostAsync($"/api/posts/{p}/redact", null)).EnsureSuccessStatusCode();

        Assert.Empty(Messages(await Find(w.Alex, "redacted")));
    }

    /// <summary>An agent's answer, redacted by its owner: none of its segments is found.</summary>
    [Fact]
    public async Task Search_ForWordsOfAnyOfARedactedAgentAnswersSegments_FindsNothing()
    {
        await using var w = await LumenLabs();
        var answer = Messages(await Find(w.Alex, "summing")).Single().GetProperty("postId").GetInt64();

        (await w.Alex.Http.PostAsync($"/api/posts/{answer}/redact", null)).EnsureSuccessStatusCode();

        Assert.Empty(Messages(await Find(w.Alex, "summing")));
        Assert.Empty(Messages(await Find(w.Alex, "drifts")));
    }

    [Fact]
    public async Task Search_ForADeletedPostsWords_FindsNothing()
    {
        await using var w = await LumenLabs();
        var q = (await w.Rosa.Post(w.CheckoutApp, "Partial refunds need a ledger entry.")).GetProperty("id").GetInt64();

        (await w.Rosa.Http.DeleteAsync($"/api/posts/{q}")).EnsureSuccessStatusCode();

        Assert.Empty(Messages(await Find(w.Rosa, "ledger")));
    }

    [Fact]
    public async Task Search_AfterAChannelIsDeleted_FindsNoneOfItsThreads()
    {
        await using var w = await LumenLabs();

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.CheckoutApp}")).EnsureSuccessStatusCode();

        Assert.Empty(Threads(await Find(w.Alex, "cart")));
    }

    [Fact]
    public async Task Search_AfterAChannelIsDeleted_FindsNoneOfItsPosts()
    {
        await using var w = await LumenLabs();

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.CheckoutApp}")).EnsureSuccessStatusCode();

        Assert.DoesNotContain(Messages(await Find(w.Alex, "refunds")), m => m.GetProperty("channelId").GetInt64() == w.CheckoutApp);
    }

    /// <summary>The index follows the events in the background; a search brings it to the head first, and so does catching up here.</summary>
    [Fact]
    public async Task DeleteChannel_TakesEverythingInItOutOfTheSearchIndex()
    {
        await using var w = await LumenLabs();

        (await w.Alex.Http.DeleteAsync($"/api/channels/{w.CheckoutApp}")).EnsureSuccessStatusCode();

        await w.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        using var c = w.App.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM search_docs WHERE channel_id=@ch", new { ch = w.CheckoutApp }));
    }

    // each filter narrows it

    [Fact]
    public async Task Search_WithoutFilters_CountsPostsInEveryChannelSheMaySee()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund");

        Assert.Equal(4, Total(r));
    }

    [Fact]
    public async Task Search_InAChannel_FindsOnlyItsPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund in:#checkout-app");

        Assert.All(Messages(r), m => Assert.Equal(w.CheckoutApp, m.GetProperty("channelId").GetInt64()));
    }

    [Fact]
    public async Task Search_InAChannelNamedWithoutItsHash_FindsItsPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund in:checkout-alerts");

        Assert.Single(Messages(r));
    }

    [Fact]
    public async Task Search_WithAFilterInCapitals_FindsTheSamePosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund IN:#Checkout-Alerts");

        Assert.Single(Messages(r));
    }

    [Fact]
    public async Task Search_InAChannelThatDoesNotExist_FindsNothing()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund in:#nowhere");

        Assert.Empty(Messages(r));
    }

    [Fact]
    public async Task Search_FromAnAgent_FindsOnlyItsPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund from:@reviewer");

        Assert.Equal(w.Reviewer.AgentId, Assert.Single(Messages(r)).GetProperty("authorId").GetInt64());
    }

    /// <summary>Rosa's reply, her post and her alert.</summary>
    [Fact]
    public async Task Search_FromAPerson_FindsEachOfTheirPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund from:@rosa");

        Assert.Equal(3, Messages(r).Length);
    }

    [Fact]
    public async Task Search_FromAPerson_FindsNobodyElsesPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund from:@rosa");

        Assert.All(Messages(r), m => Assert.Equal(w.Rosa.Id, m.GetProperty("authorId").GetInt64()));
    }

    [Fact]
    public async Task Search_FromAPersonInAChannel_AppliesBothFilters()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund from:@rosa in:#checkout-app");

        Assert.Equal(2, Messages(r).Length);
    }

    /// <summary>Two of one filter: either.</summary>
    [Fact]
    public async Task Search_FromTwoAuthors_FindsEitherAuthorsPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund from:@rosa from:@reviewer in:#checkout-app");

        Assert.Equal(3, Messages(r).Length);
    }

    [Fact]
    public async Task Search_ForThreadsOnly_FindsThreadsAndNoPosts()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund is:thread");

        Assert.Single(Threads(r));
        Assert.Empty(Messages(r));
    }

    [Fact]
    public async Task Search_ForThreadsOnly_SaysSoInTheQuery()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var r = await Find(w.Rosa, "refund is:thread");

        Assert.True(r.GetProperty("query").GetProperty("isThread").GetBoolean());
    }

    [Fact]
    public async Task Search_WithOnlyFilters_ListsTheNewestFirst()
    {
        var (w, _) = await LumenLabsWithCheckoutAlerts();
        await using var _w = w;

        var latest = Messages(await Find(w.Rosa, "from:@rosa"));

        Assert.Equal("Refund alert: rounding job failed.", Plain(latest[0].GetProperty("snippet").GetString()!));
    }

    // the index rebuilds from zero to the same rows

    /// <summary>Guards the comparisons below: the index holds the agent's answer before it is rebuilt.</summary>
    [Fact]
    public async Task SearchIndex_CaughtUp_HoldsAnAgentsAnswer()
    {
        await using var w = await LumenLabsWithRedactedAndDeletedPosts();

        var rows = IndexRows(w.App);

        Assert.Contains("summing", rows);
    }

    [Fact]
    public async Task RebuildSearchIndex_FromZero_MakesTheSameRows()
    {
        await using var w = await LumenLabsWithRedactedAndDeletedPosts();
        var before = IndexRows(w.App);

        (await w.Alex.Http.PostAsync("/api/admin/projections/search/rebuild", null)).EnsureSuccessStatusCode();

        Assert.Equal(before, IndexRows(w.App));
    }

    [Fact]
    public async Task RebuildSearchIndex_FromZero_AnswersTheSame()
    {
        await using var w = await LumenLabsWithRedactedAndDeletedPosts();
        var before = (await Find(w.Rosa, "rounding")).GetRawText();

        (await w.Alex.Http.PostAsync("/api/admin/projections/search/rebuild", null)).EnsureSuccessStatusCode();

        Assert.Equal(before, (await Find(w.Rosa, "rounding")).GetRawText());
    }

    /// <summary>FTS5's own integrity check fails with an error if the full-text table is inconsistent.</summary>
    [Fact]
    public async Task RebuildSearchIndex_FromZero_PassesTheFullTextIntegrityCheck()
    {
        await using var w = await LumenLabsWithRedactedAndDeletedPosts();

        (await w.Alex.Http.PostAsync("/api/admin/projections/search/rebuild", null)).EnsureSuccessStatusCode();

        using var c = w.App.Sql();
        Assert.Null(Record.Exception(() => c.Execute("INSERT INTO search_fts(search_fts, rank) VALUES ('integrity-check', 1)")));
    }

    [Fact]
    public async Task Projections_ListTheSearchIndex()
    {
        await using var w = await LumenLabs();

        var status = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/admin/projections");

        Assert.Contains(status.EnumerateArray(), s => s.GetProperty("name").GetString() == "search" && s.GetProperty("title").GetString() == "Search");
    }
}
