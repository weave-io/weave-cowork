using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Forum channels (everyday conversation, slice 11): each post is a thread of its own, with a title and at least one tag from the forum's
/// list (a label on the thread); the forum lists its posts with their tags; an agent may answer every new post first, as if mentioned.
/// </summary>
public class ForumTests
{
    static async Task<long> Forum(Person who, string name, string[] tags, long? answeredBy = null) =>
        (await (await who.Http.PostAsJsonAsync("/api/channels", new { name, kind = "forum", tags, answeredBy })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
    static Task<HttpResponseMessage> NewPost(Person who, long forum, string title, string body, params string[] tags) =>
        who.Http.PostAsJsonAsync($"/api/channels/{forum}/posts", new { body, title, tags });
    static async Task<JsonElement> Threads(Person who, long forum) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{forum}/threads?filter=all");

    [Fact]
    public async Task NewPost_IsAThreadWithItsTitleAndTags()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds", "payments", "mobile"]);

        (await NewPost(alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).EnsureSuccessStatusCode();

        var post = (await Threads(alex, forum)).EnumerateArray().Single();
        Assert.Equal(("Why do refunds take three days?", "refunds"), (post.GetProperty("title").GetString(), post.GetProperty("tags")[0].GetString()));
    }

    [Fact]
    public async Task NewPost_WithoutATag_IsABadRequestThatSaysSo()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds"]);

        var r = await NewPost(alex, forum, "Why do refunds take three days?", "A customer asked.");

        Assert.Equal((HttpStatusCode.BadRequest, "Pick at least one tag: #checkout-questions needs one."),
            (r.StatusCode, (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));
    }

    [Fact]
    public async Task NewPost_WithATagTheForumHasnt_IsABadRequest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds"]);

        var r = await NewPost(alex, forum, "Pay button hidden", "On small phones.", "mobile");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task NewPost_WithoutATitle_IsABadRequest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds"]);

        var r = await NewPost(alex, forum, "", "A customer asked.", "refunds");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Tag_IsALabelOnThePostsThreadInItsStream()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds"]);

        var post = (await (await NewPost(alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var labelled = app.Events("ThreadLabelled").Single();
        Assert.Equal(($"thread-{post}", "tag", "refunds"), (labelled.StreamId, labelled.Data.GetProperty("key").GetString(), labelled.Data.GetProperty("value").GetString()));
    }

    [Fact]
    public async Task Untag_TheLastTag_IsRefused()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var forum = await Forum(alex, "checkout-questions", ["refunds", "payments"]);
        var post = (await (await NewPost(alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

        var r = await alex.Http.DeleteAsync($"/api/threads/{post}/tags/refunds");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task NewPost_InAForumAnsweredFirstByAnAgent_GivesItTheWork()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var forum = await Forum(w.Alex, "checkout-questions", ["refunds"], w.Reviewer.AgentId);

        (await NewPost(w.Alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).EnsureSuccessStatusCode();

        Assert.Contains("A customer asked.", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task TagTool_ByTheAgentWorkingOnThePost_AddsATagFromTheList()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var forum = await Forum(w.Alex, "checkout-questions", ["refunds", "payments"], w.Reviewer.AgentId);
        var post = (await (await NewPost(w.Alex, forum, "Can a customer pay with two cards?", "Split payments.", "refunds")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();

        var (text, error) = await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_tag_post", new { tag = "payments" }, post);

        Assert.Equal(($"Post {post} is tagged refunds, payments.", false), (text, error));
    }

    [Fact]
    public async Task NewPost_GivesTheAgentAnsweringFirstItsTitleWithTheDetails()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var forum = await Forum(w.Alex, "checkout-questions", ["refunds"], w.Reviewer.AgentId);

        (await NewPost(w.Alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).EnsureSuccessStatusCode();

        Assert.Contains("Why do refunds take three days?\n\nA customer asked.", (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task NewPost_InAForumWhoseAnsweringAgentLeftIt_IsStillAThreadWithItsTitle()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var forum = await Forum(w.Alex, "checkout-questions", ["refunds"], w.Reviewer.AgentId);
        (await w.Alex.Http.DeleteAsync($"/api/channels/{forum}/members/{w.Reviewer.AgentId}")).EnsureSuccessStatusCode();

        (await NewPost(w.Alex, forum, "Why do refunds take three days?", "A customer asked.", "refunds")).EnsureSuccessStatusCode();

        Assert.Equal("Why do refunds take three days?", (await Threads(w.Alex, forum)).EnumerateArray().Single().GetProperty("title").GetString());
    }
}
