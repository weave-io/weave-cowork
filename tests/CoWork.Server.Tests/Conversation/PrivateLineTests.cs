using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// A mention that didn't reach its agent (its grant refused, or it isn't in the project or the channel, or has no runner) is told only to whoever
/// asked, in a private line under their post that says why and who has been asked to fix it; once someone fixes it, the line says so. Nobody else
/// sees anything, and no thread opens for it (decided 12 December 2026).
/// </summary>
public class PrivateLineTests
{
    static Task<ProjectWorld> ReviewerTakingWorkFromAlexOnly() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");

    /// <summary>reviewer takes work from Checkout app's members; Jo, who isn't one, was added to #checkout-app by hand.</summary>
    static async Task<ProjectWorld> JoInTheChannelButNotTheProject()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{w.Jo.Id}", null)).EnsureSuccessStatusCode();
        return w;
    }

    static async Task<long> RosaAsksReviewer(ProjectWorld w) => Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));

    static async Task<JsonElement[]> Lines(Person who, long channel) => (await Json(await who.Http.GetAsync($"/api/channels/{channel}/private-lines"))).EnumerateArray().ToArray();

    static async Task<JsonElement> TheOnlyLine(Person who, long channel) => Assert.Single(await Lines(who, channel));

    static string Says(JsonElement line) => line.GetProperty("says").GetString()!;
    static string Asked(JsonElement line) => line.GetProperty("asked").GetString()!;

    [Fact]
    public async Task Mention_RefusedByTheGrant_OpensNoThread()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var post = await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding");

        Assert.False(post.GetProperty("hasThread").GetBoolean());
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_RecordsOnlyTheRefusalOnThePostsThread()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var post = await RosaAsksReviewer(w);

        Assert.Equal(new[] { "WorkRefused" }, w.App.Sql().Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"thread-{post}" }));
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_PostsNothingAsTheAgent()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksReviewer(w);

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE author_id=@a", new { a = w.Reviewer.AgentId }));
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_GivesWhoeverAskedALineUnderTheirPost()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        var post = await RosaAsksReviewer(w);

        Assert.Equal(post, (await TheOnlyLine(w.Rosa, w.Channel)).GetProperty("postId").GetInt64());
    }

    [Fact]
    public async Task Mention_RefusedByTheGrant_ShowsNobodyElseALine()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksReviewer(w);

        Assert.Empty(await Lines(w.Sam, w.Channel));
    }

    [Fact]
    public async Task Line_ForAnOwnerOnlyGrant_SaysWhoTheAgentTakesWorkFrom()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksReviewer(w);

        Assert.Equal("reviewer didn't take this: in Checkout app it only takes work from Alex.", Says(await TheOnlyLine(w.Rosa, w.Channel)));
    }

    [Fact]
    public async Task Line_ForAnOwnerOnlyGrant_SaysTheOwnerHasBeenAsked()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();

        await RosaAsksReviewer(w);

        Assert.Equal("Alex has been asked to let others give it work.", Asked(await TheOnlyLine(w.Rosa, w.Channel)));
    }

    [Fact]
    public async Task Line_OnceTheOwnerWidensTheGrant_SaysWhoLetTheAgentTakeWork()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await RosaAsksReviewer(w);

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();

        Assert.Equal("Alex let reviewer take work from anyone in Checkout app.", (await TheOnlyLine(w.Rosa, w.Channel)).GetProperty("fixed").GetString());
    }

    [Fact]
    public async Task Line_ClosedByWhoeverAsked_IsGone()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await RosaAsksReviewer(w);
        var line = (await TheOnlyLine(w.Rosa, w.Channel)).GetProperty("id").GetInt64();

        (await w.Rosa.Http.PostAsync($"/api/private-lines/{line}/close", null)).EnsureSuccessStatusCode();

        Assert.Empty(await Lines(w.Rosa, w.Channel));
    }

    [Fact]
    public async Task Line_ClosedBySomeoneElse_IsRefused()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        await RosaAsksReviewer(w);
        var line = (await TheOnlyLine(w.Rosa, w.Channel)).GetProperty("id").GetInt64();

        var r = await w.Sam.Http.PostAsync($"/api/private-lines/{line}/close", null);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Line_ForAMembersOnlyGrant_SaysTheLeadsHaveBeenAskedToAddWhoeverAsked()
    {
        await using var w = await JoInTheChannelButNotTheProject();

        await w.Jo.Post(w.Channel, "@reviewer please fix the rounding");

        var line = await TheOnlyLine(w.Jo, w.Channel);
        Assert.Equal(("reviewer didn't take this: it only takes work from Checkout app's members.", "Alex has been asked to add you."), (Says(line), Asked(line)));
    }

    [Fact]
    public async Task Line_ForAMembersOnlyGrant_OnceALeadAddsWhoeverAsked_SaysSo()
    {
        await using var w = await JoInTheChannelButNotTheProject();
        await w.Jo.Post(w.Channel, "@reviewer please fix the rounding");

        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{w.Jo.Id}", new { role = "member" })).EnsureSuccessStatusCode();

        Assert.Equal("Alex added you to Checkout app.", (await TheOnlyLine(w.Jo, w.Channel)).GetProperty("fixed").GetString());
    }

    [Fact]
    public async Task Line_InAThread_IsUnderTheReplyThatMentionedTheAgent()
    {
        await using var w = await ReviewerTakingWorkFromAlexOnly();
        var root = Id(await w.Sam.Post(w.Channel, "the refunds are a cent short"));

        var reply = Id(await w.Rosa.Post(w.Channel, "@reviewer can you look?", root));

        Assert.Equal(reply, (await TheOnlyLine(w.Rosa, w.Channel)).GetProperty("postId").GetInt64());
    }

    [Fact]
    public async Task Mention_OfOneAgentThatTookItAndOneThatDidNot_StillOpensTheThread()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var researcher = await FakeRunner.Enrol(w.App, w.Alex, "researcher");

        var post = await w.Rosa.Post(w.Channel, "@reviewer and @researcher, the rounding");

        await researcher.DisposeAsync();
        Assert.True(post.GetProperty("hasThread").GetBoolean());
    }
}
