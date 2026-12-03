using System.Net;
using System.Net.Http.Json;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A private channel's threads are only for its members: someone outside it doesn't see, rename or read them, and once added sees
/// them without what was said before counting as unread.</summary>
public class PrivateChannelThreadTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>); Alex made #leads, private, with reviewer in it but not Rosa, and asked reviewer
    /// there about the refund budget.</summary>
    static async Task<(ProjectWorld W, long Leads, long Root)> AThreadInAPrivateChannelRosaIsNotIn()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var leads = await w.Alex.Channel("leads", priv: true);
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        var root = Id(await w.Alex.Post(leads, "@reviewer what is the Q4 refund budget?"));
        await w.Reviewer.NextDelivery();
        return (w, leads, root);
    }

    [Fact]
    public async Task ThreadList_ForAMemberOfAPrivateChannel_ShowsItsThreads()
    {
        var (w, leads, _) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        var listed = await Listed(w.Alex, leads);

        Assert.Single(listed);
    }

    [Fact]
    public async Task ThreadList_ForSomeoneOutsideAPrivateChannel_LeavesOutItsThreads()
    {
        var (w, leads, _) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        var listed = await Listed(w.Rosa, leads);

        Assert.Empty(listed);
    }

    [Fact]
    public async Task Threads_OfAPrivateChannelSheIsNotIn_AreNotFound()
    {
        var (w, leads, _) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        var r = await w.Rosa.Http.GetAsync($"/api/channels/{leads}/threads");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RenameThread_InAPrivateChannelSheIsNotIn_IsNotFound()
    {
        var (w, _, root) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        var r = await w.Rosa.Http.PutAsJsonAsync($"/api/threads/{root}/title", new { title = "mine" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ReadThread_InAPrivateChannelSheIsNotIn_IsNotFound()
    {
        var (w, _, root) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        var r = await w.Rosa.Http.PostAsync($"/api/threads/{root}/read", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ThreadList_AfterSheIsAddedToAPrivateChannel_ShowsItsThreads()
    {
        var (w, leads, _) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;

        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();

        Assert.Single(await Listed(w.Rosa, leads));
    }

    [Fact]
    public async Task ThreadList_AfterSheIsAddedToAPrivateChannel_CountsNothingSaidBeforeAsUnread()
    {
        var (w, leads, root) = await AThreadInAPrivateChannelRosaIsNotIn();
        await using var _w = w;
        await w.Reviewer.Say(root, "40k.");
        await Wait.Until(async () => Unread((await Listed(w.Alex, leads))[0]) == 1, "Alex's unread reply");

        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();

        Assert.Equal(0, Unread((await Listed(w.Rosa, leads))[0]));
    }
}
