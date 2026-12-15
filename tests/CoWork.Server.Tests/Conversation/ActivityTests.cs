using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Activity (everyday conversation, slice 4): besides mentions and requests, a person's activity has the asks they answer, unread replies in
/// threads they take part in, reactions others added to their posts, and their private lines still waiting on someone. Asks count towards
/// the badge; reactions never do.
/// </summary>
public class ActivityTests
{
    static async Task<JsonElement> ActivityOf(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/activity");
    static async Task<JsonElement> UnreadOf(Person p) => await p.Http.GetFromJsonAsync<JsonElement>("/api/unread");

    /// <summary>Rosa asked reviewer (Alex's agent) something; it asks Alex to run git log.</summary>
    static async Task<(PersonalAgentWorld W, long Thread)> ReviewerAsksAlex()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer what changed in refunds?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, "req-1", "git log -3", [new PermissionOption("once", "Allow once", "allow_once")]));
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='ask'") == 1, "the ask");
        return (w, thread);
    }

    [Fact]
    public async Task Asks_WaitingForTheAgentsOwner_AreInTheOwnersActivity()
    {
        var (w, _) = await ReviewerAsksAlex();
        await using var _w = w;

        var activity = await ActivityOf(w.Alex);

        Assert.Equal("git log -3", activity.GetProperty("asks").EnumerateArray().Single().GetProperty("title").GetString());
    }

    [Fact]
    public async Task Asks_ForSomeoneElse_AreNotInYourActivity()
    {
        var (w, _) = await ReviewerAsksAlex();
        await using var _w = w;

        var activity = await ActivityOf(w.Rosa);

        Assert.Empty(activity.GetProperty("asks").EnumerateArray());
    }

    [Fact]
    public async Task Unread_CountsTheAsksAPersonAnswers()
    {
        var (w, _) = await ReviewerAsksAlex();
        await using var _w = w;

        var unread = await UnreadOf(w.Alex);

        Assert.Equal(1, unread.GetProperty("asks").GetInt32());
    }

    [Fact]
    public async Task Asks_OnceAnswered_LeaveTheActivity()
    {
        var (w, _) = await ReviewerAsksAlex();
        await using var _w = w;
        var ask = w.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE kind='ask'");

        (await w.Alex.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "once" })).EnsureSuccessStatusCode();

        Assert.Empty((await ActivityOf(w.Alex)).GetProperty("asks").EnumerateArray());
    }

    [Fact]
    public async Task Replies_InAThreadYouStarted_AreInYourActivityWithTheLatest()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "@reviewer how do refunds round?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Half-up per line.");
        await w.Reviewer.End(thread);
        await w.App.SettleViews();

        var reply = (await ActivityOf(w.Rosa)).GetProperty("replies").EnumerateArray().Single();

        Assert.Equal((thread, "Half-up per line."), (reply.GetProperty("threadId").GetInt64(), reply.GetProperty("excerpt").GetString()));
    }

    [Fact]
    public async Task Replies_InAThreadYouDidntTakePartIn_AreNotInYourActivity()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer how do refunds round?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Half-up per line.");
        await w.Reviewer.End(thread);
        await w.App.SettleViews();

        Assert.Empty((await ActivityOf(w.Rosa)).GetProperty("replies").EnumerateArray());
    }

    [Fact]
    public async Task Reactions_ToYourPosts_AreInYourActivityWithoutYourOwn()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        var checklist = (await rosa.Post(ch, "Thursday's release, the checklist")).GetProperty("id").GetInt64();
        (await rosa.Http.PutAsync($"/api/posts/{checklist}/reactions/{Uri.EscapeDataString("👍")}", null)).EnsureSuccessStatusCode();
        (await alex.Http.PutAsync($"/api/posts/{checklist}/reactions/{Uri.EscapeDataString("👍")}", null)).EnsureSuccessStatusCode();

        var reacted = (await ActivityOf(rosa)).GetProperty("reactions").EnumerateArray().Single();

        Assert.Equal(new[] { alex.Id }, reacted.GetProperty("reactions")[0].GetProperty("memberIds").EnumerateArray().Select(m => m.GetInt64()));
    }

    [Fact]
    public async Task Reactions_DontCountTowardsTheBadge()
    {
        using var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var ch = await alex.Channel("checkout-app");
        var checklist = (await rosa.Post(ch, "Thursday's release, the checklist")).GetProperty("id").GetInt64();

        (await alex.Http.PutAsync($"/api/posts/{checklist}/reactions/{Uri.EscapeDataString("🎉")}", null)).EnsureSuccessStatusCode();

        var unread = await UnreadOf(rosa);
        Assert.Equal((0L, 0L, 0L), (unread.GetProperty("mentions").GetInt64(), unread.GetProperty("requests").GetInt64(), unread.GetProperty("asks").GetInt64()));
    }

    [Fact]
    public async Task Waiting_AMentionAnAgentDidntTake_IsWaitingOnWhoeverCanFixIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var design = await w.Alex.Channel("design");                // reviewer isn't in #design
        await w.Rosa.Post(design, "@reviewer check the spacing");
        await w.App.SettleViews();

        var waiting = (await ActivityOf(w.Rosa)).GetProperty("waiting").EnumerateArray().Single();

        Assert.Contains("has been asked", waiting.GetProperty("asked").GetString());
    }

    [Fact]
    public async Task Reactions_AnAgentsEyesOnYourMention_AreNotInYourActivity()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await w.Rosa.Post(w.Channel, "@reviewer how do refunds round?");
        await w.Reviewer.NextDelivery();

        Assert.Empty((await ActivityOf(w.Rosa)).GetProperty("reactions").EnumerateArray());
    }
}
