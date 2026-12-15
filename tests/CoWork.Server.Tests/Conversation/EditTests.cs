using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Edits with history (everyday conversation, slice 3): only its author edits a message; everyone who sees it sees its versions. An edit to a
/// message an agent was given reaches that agent as a reply marked as an edit, unless the author says not to. Redacting a message redacts
/// its edits too, and search finds the new words.
/// </summary>
public class EditTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long Channel) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    static async Task<World> CheckoutAppWithAlexAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new World(app, alex, rosa, await alex.Channel("checkout-app"));
    }

    static async Task<long> Posts(Person who, long channel, string body, long? thread = null) => (await who.Post(channel, body, thread)).GetProperty("id").GetInt64();
    static Task<HttpResponseMessage> Edit(Person who, long post, string body, bool? tell = null) => who.Http.PutAsJsonAsync($"/api/posts/{post}", new { body, tellAgents = tell });
    static async Task<JsonElement> History(Person who, long post) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/posts/{post}/history");

    [Fact]
    public async Task Edit_ByItsAuthor_ChangesWhatThePostSays()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh refunds round per line");

        (await Edit(w.Rosa, typo, "the refunds round per line")).EnsureSuccessStatusCode();

        var feed = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Channel}/posts");
        Assert.Equal("the refunds round per line", feed.EnumerateArray().Single(p => p.GetProperty("id").GetInt64() == typo).GetProperty("body").GetString());
    }

    [Fact]
    public async Task Edit_IsRecordedInThePostsStreamAsTheAuthors()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh refunds");

        (await Edit(w.Rosa, typo, "the refunds")).EnsureSuccessStatusCode();

        var edited = w.App.Events("MessageEdited").Single();
        Assert.Equal(($"channel-{w.Channel}", (long?)w.Rosa.Id), (edited.StreamId, edited.ActorId));
    }

    [Fact]
    public async Task Edit_ShowsWhenThePostWasEdited()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var typo = await Posts(w.Rosa, w.Channel, "teh refunds");

        var edited = await (await Edit(w.Rosa, typo, "the refunds")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(JsonValueKind.Number, edited.GetProperty("editedAt").ValueKind);
    }

    [Fact]
    public async Task Edit_SomeoneElsesMessage_IsForbidden()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var rosas = await Posts(w.Rosa, w.Channel, "the refunds round per line");

        var r = await Edit(w.Alex, rosas, "the refunds round per order");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Edit_ToNothing_IsABadRequest()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var mine = await Posts(w.Rosa, w.Channel, "the refunds round per line");

        var r = await Edit(w.Rosa, mine, "   ");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Edit_WithTheSameWords_RecordsNothing()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var mine = await Posts(w.Rosa, w.Channel, "the refunds round per line");

        (await Edit(w.Rosa, mine, "the refunds round per line")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.Events("MessageEdited"));
    }

    [Fact]
    public async Task History_ListsEveryVersionOldestFirst()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var mine = await Posts(w.Rosa, w.Channel, "teh refunds");
        (await Edit(w.Rosa, mine, "the refunds")).EnsureSuccessStatusCode();
        (await Edit(w.Rosa, mine, "the refunds round per line")).EnsureSuccessStatusCode();

        var history = await History(w.Alex, mine);

        Assert.Equal(new[] { "teh refunds", "the refunds", "the refunds round per line" },
            history.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("body").GetString()));
    }

    [Fact]
    public async Task History_OfAPostInAPrivateChannelTheCallerIsntIn_IsNotFound()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var leads = await w.Alex.Channel("leads", priv: true);
        var budget = await Posts(w.Alex, leads, "The Q4 budget is 40k");
        (await Edit(w.Alex, budget, "The Q4 budget is 45k")).EnsureSuccessStatusCode();

        var r = await w.Rosa.Http.GetAsync($"/api/posts/{budget}/history");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Redact_AnEditedMessage_RedactsEveryVersion()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var mine = await Posts(w.Rosa, w.Channel, "my card is 4111 1111");
        (await Edit(w.Rosa, mine, "my card is 4111 1111 1111 1111")).EnsureSuccessStatusCode();

        (await w.Rosa.Http.PostAsync($"/api/posts/{mine}/redact", null)).EnsureSuccessStatusCode();

        var history = await History(w.Alex, mine);
        Assert.All(history.GetProperty("versions").EnumerateArray(), v => Assert.Equal(Redaction.Text, v.GetProperty("body").GetString()));
    }

    [Fact]
    public async Task Edit_OfAMessageAnAgentWasGiven_GivesTheAgentTheNewWordsAsAnEdit()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var asked = await Posts(w.Rosa, w.Channel, "@reviewer check how refunds round");
        await w.Reviewer.NextDelivery();

        (await Edit(w.Rosa, asked, "@reviewer check how refunds round. Treat half-even in src/tax.ts as the truth.")).EnsureSuccessStatusCode();
        await w.Reviewer.End(asked);

        var edit = await w.Reviewer.NextDelivery();
        Assert.Contains("edited=\"true\"", edit.Text);
        Assert.Contains("Treat half-even in src/tax.ts as the truth.", edit.Text);
    }

    [Fact]
    public async Task Edit_WithTellAgentsOff_GivesTheAgentNothing()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var asked = await Posts(w.Rosa, w.Channel, "@reviewer check how refunds round");
        await w.Reviewer.NextDelivery();

        (await Edit(w.Rosa, asked, "@reviewer check how refunds round, please", tell: false)).EnsureSuccessStatusCode();

        Assert.Empty(w.App.Events("MessageDelivered").Where(e => e.Data.TryGetProperty("edit", out _)));
    }

    [Fact]
    public async Task History_SaysWhichAgentsWereTold()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var asked = await Posts(w.Rosa, w.Channel, "@reviewer check how refunds round");
        await w.Reviewer.NextDelivery();
        (await Edit(w.Rosa, asked, "@reviewer check how refunds round, per line")).EnsureSuccessStatusCode();

        var history = await History(w.Rosa, asked);

        Assert.Equal(new[] { w.Reviewer.AgentId }, history.GetProperty("versions")[1].GetProperty("toldAgentIds").EnumerateArray().Select(x => x.GetInt64()));
    }

    [Fact]
    public async Task Search_AfterAnEdit_FindsTheNewWords()
    {
        using var w = await CheckoutAppWithAlexAndRosa();
        var mine = await Posts(w.Rosa, w.Channel, "refunds round per line");
        (await Edit(w.Rosa, mine, "refunds round halfeven per order")).EnsureSuccessStatusCode();

        async Task<int> Found() => (await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/search?q=halfeven")).GetProperty("messages").GetProperty("items").GetArrayLength();

        await Wait.Until(async () => await Found() > 0, "search to find the edit's words");
    }

    [Fact]
    public async Task Edit_ThatMentionsAnAgentForTheFirstTime_GivesItTheWork()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var question = await Posts(w.Rosa, w.Channel, "how do refunds round?");

        (await Edit(w.Rosa, question, "@reviewer how do refunds round?")).EnsureSuccessStatusCode();

        Assert.Contains("@reviewer how do refunds round?", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Edit_ThatMentionsAnAgentForTheFirstTime_OpensTheThreadOnThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var question = await Posts(w.Rosa, w.Channel, "how do refunds round?");

        (await Edit(w.Rosa, question, "@reviewer how do refunds round?")).EnsureSuccessStatusCode();

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@question", new { question }));
    }

    [Fact]
    public async Task Edit_ThatTakesAMentionAway_StopsNobody()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var asked = await Posts(w.Rosa, w.Channel, "@reviewer how do refunds round?");
        await w.Reviewer.NextDelivery();

        (await Edit(w.Rosa, asked, "how do refunds round?", tell: false)).EnsureSuccessStatusCode();

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns"));
    }
}
