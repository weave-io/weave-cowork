using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Unread replies per thread: counted for each person until they open the thread or write in it; and "waiting for me", the threads with
/// an ask for whoever answers for the agent.</summary>
public class ThreadUnreadTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members; Rosa asked reviewer whether
    /// she can push the refund fix and reviewer replied "Looking.", which Rosa's thread now counts as unread.</summary>
    static async Task<(ProjectWorld W, long Root)> ReviewerRepliedToRosa()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var root = Id(await w.Rosa.Post(w.Channel, "@reviewer can I push the refund fix?"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "Looking.");
        await Wait.Until(async () => Unread(await Thread(w.Rosa, w.Channel, root)) == 1, "Rosa's unread reply");
        return (w, root);
    }

    static async Task Read(Person who, long root) => (await who.Http.PostAsync($"/api/threads/{root}/read", null)).EnsureSuccessStatusCode();

    /// <summary>reviewer asks to push; Alex owns reviewer, so the ask is his to answer.</summary>
    static async Task<(ProjectWorld W, long Root)> ReviewerAsksAlex()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var root = Id(await w.Rosa.Post(w.Channel, "@reviewer can I push the refund fix?"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "req-1", "push to cowork/refunds",
            new[] { new PermissionOption("allow", "Allow once", "allow_once"), new PermissionOption("deny", "Deny", "reject_once") }));
        return (w, root);
    }

    [Fact]
    public async Task Unread_AfterAnAgentReplies_CountsTheReplyForWhoStartedTheThread()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var root = Id(await w.Rosa.Post(w.Channel, "@reviewer can I push the refund fix?"));
        await w.Reviewer.NextDelivery();

        await w.Reviewer.Say(root, "Looking.");

        await Wait.Until(async () => Unread(await Thread(w.Rosa, w.Channel, root)) == 1, "Rosa's unread reply");
    }

    [Fact]
    public async Task Unread_AfterAnAgentReplies_CountsTheReplyForEveryoneInTheChannel()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;

        var sams = await Thread(w.Sam, w.Channel, root);

        Assert.Equal(1, Unread(sams));
    }

    [Fact]
    public async Task ReadThread_LeavesNothingUnread()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;

        await Read(w.Rosa, root);

        Assert.Equal(0, Unread(await Thread(w.Rosa, w.Channel, root)));
    }

    /// <summary>Each person's unread replies are their own.</summary>
    [Fact]
    public async Task ReadThread_LeavesOthersUnreadRepliesAlone()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;

        await Read(w.Rosa, root);

        Assert.Equal(1, Unread(await Thread(w.Sam, w.Channel, root)));
    }

    [Fact]
    public async Task ReadThread_Again_RecordsNothingNew()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;
        await Read(w.Rosa, root);

        await Read(w.Rosa, root);

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='ThreadRead' AND stream_id=@s", new { s = $"person-{w.Rosa.Id}" }));
    }

    /// <summary>Writing in a thread reads it; your own replies are never unread.</summary>
    [Fact]
    public async Task Reply_LeavesNothingUnreadForItsAuthor()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;

        await w.Sam.Post(w.Channel, "Please check the totals too.", root);

        Assert.Equal(0, Unread(await Thread(w.Sam, w.Channel, root)));
    }

    [Fact]
    public async Task Reply_IsUnreadForSomeoneWhoReadTheThreadBefore()
    {
        var (w, root) = await ReviewerRepliedToRosa();
        await using var _w = w;
        await Read(w.Rosa, root);

        await w.Sam.Post(w.Channel, "Please check the totals too.", root);

        Assert.Equal(1, Unread(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task Thread_WithAnAskForWhoeverAnswersForTheAgent_IsWaiting()
    {
        var (w, root) = await ReviewerAsksAlex();
        await using var _w = w;

        await Wait.Until(async () => State(await Thread(w.Alex, w.Channel, root)) == "waiting", "the ask");
    }

    [Fact]
    public async Task Threads_WaitingForMe_ListThreadsWithAnAskForMe()
    {
        var (w, root) = await ReviewerAsksAlex();
        await using var _w = w;
        await Wait.Until(async () => State(await Thread(w.Alex, w.Channel, root)) == "waiting", "the ask");

        var waiting = await Threads(w.Alex, w.Channel, "waiting");

        Assert.Equal(new[] { root }, waiting);
    }

    [Fact]
    public async Task Threads_WaitingForMe_LeaveOutAsksForSomeoneElse()
    {
        var (w, root) = await ReviewerAsksAlex();
        await using var _w = w;
        await Wait.Until(async () => State(await Thread(w.Alex, w.Channel, root)) == "waiting", "the ask");

        var waiting = await Threads(w.Rosa, w.Channel, "waiting");

        Assert.Empty(waiting);
    }
}
