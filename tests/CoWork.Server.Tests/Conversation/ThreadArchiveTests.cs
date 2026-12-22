using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Archive thread (Conversation, thread archive slice 3): whoever started a thread, whoever answers for one of its agents or a project
/// lead archives it. ThreadArchived in thread-{root} says who and why; the thread leaves the list for Archived, takes no more posts, its tasks are
/// over, and its whole history stays: in search (marked archived) and for agents.</summary>
public class ThreadArchiveTests
{
    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) where Rosa asked reviewer (Alex's personal agent) to fix the rounding; it resolved
    /// the thread "Rounding fixed" and its turn ended.</summary>
    sealed record ADoneThread(ProjectWorld W, long Thread) : IAsyncDisposable
    {
        public List<StoredEvent> Archived => W.App.Events("ThreadArchived").Where(e => e.StreamId == $"thread-{Thread}").ToList();
        public Task<HttpResponseMessage> ArchiveAs(Person who) => who.Http.PostAsync($"/api/threads/{Thread}/archive", null);
        public ValueTask DisposeAsync() => W.DisposeAsync();
    }

    static async Task<ADoneThread> ReviewerResolvedRosasThread()
    {
        var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "The tax rounds per line; it now rounds the total.");
        await Resolve(w.App, w.Reviewer, thread, "Rounding fixed");
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn to end");
        return new ADoneThread(w, thread);
    }

    static async Task<ADoneThread> RosaArchivedHerDoneThread()
    {
        var t = await ReviewerResolvedRosasThread();
        (await t.ArchiveAs(t.W.Rosa)).EnsureSuccessStatusCode();
        return t;
    }

    static async Task<JsonElement> Body(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
    static Task<HttpResponseMessage> MakeLead(ProjectWorld w, Person who) => w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/members/{who.Id}", new { role = "lead" });

    // ---- who may archive ----

    [Fact]
    public async Task Archive_ByWhoeverStartedTheThread_RecordsThreadArchivedInTheThreadsStream()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var r = await t.ArchiveAs(t.W.Rosa);

        Assert.Equal((HttpStatusCode.OK, 1), (r.StatusCode, t.Archived.Count));
    }

    [Fact]
    public async Task ThreadArchived_ByAPerson_SaysWhoArchivedItAndThatAPersonDid()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var archived = t.Archived.Single();

        Assert.Equal((t.W.Rosa.Id, "person", t.Thread, t.W.Channel), (archived.ActorId, archived.Str("why"), archived.Long("threadId"), archived.Long("channelId")));
    }

    [Fact]
    public async Task Archive_ByAProjectLeadWhoDidNotStartIt_IsAllowed()
    {
        await using var t = await ReviewerResolvedRosasThread();
        (await MakeLead(t.W, t.W.Sam)).EnsureSuccessStatusCode();

        var r = await t.ArchiveAs(t.W.Sam);

        Assert.Equal((HttpStatusCode.OK, t.W.Sam.Id), (r.StatusCode, t.Archived.Single().ActorId));
    }

    [Fact]
    public async Task Archive_ByWhoeverAnswersForItsAgent_IsAllowed()
    {
        await using var t = await ReviewerResolvedRosasThread();
        (await MakeLead(t.W, t.W.Rosa)).EnsureSuccessStatusCode();
        (await t.W.Alex.Http.PutAsJsonAsync($"/api/projects/{t.W.Project}/members/{t.W.Alex.Id}", new { role = "member" })).EnsureSuccessStatusCode();     // Alex owns reviewer, and is no lead (a contributor)

        var r = await t.ArchiveAs(t.W.Alex);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Archive_BySomeoneWhoNeitherStartedItNorAnswersForItsAgentsNorLeads_IsForbidden()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var r = await t.ArchiveAs(t.W.Sam);

        Assert.Equal((HttpStatusCode.Forbidden, 0), (r.StatusCode, t.Archived.Count));
    }

    [Fact]
    public async Task Archive_BySomeoneWhoCannotSeeTheChannel_FindsNoSuchThread()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var r = await t.ArchiveAs(t.W.Jo);          // Jo isn't in the project

        Assert.Equal((HttpStatusCode.NotFound, 0), (r.StatusCode, t.Archived.Count));
    }

    [Fact]
    public async Task Thread_ForWhoeverMayArchiveIt_SaysTheyCan()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var thread = await Json(await t.W.Rosa.Http.GetAsync($"/api/threads/{t.Thread}"));

        Assert.True(thread.GetProperty("canArchive").GetBoolean());
    }

    [Fact]
    public async Task Thread_ForSomeoneWhoMayNotArchiveIt_SaysTheyCannot()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var thread = await Json(await t.W.Sam.Http.GetAsync($"/api/threads/{t.Thread}"));

        Assert.False(thread.GetProperty("canArchive").GetBoolean());
    }

    // ---- when it's refused ----

    [Fact]
    public async Task Archive_WhileATurnRuns_IsRefusedAsBusy()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(thread, "Looking at the tax code.");

        var r = await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null);

        Assert.Equal((HttpStatusCode.Conflict, 0), (r.StatusCode, w.App.Events("ThreadArchived").Count));
    }

    [Fact]
    public async Task Archive_WhileAnAskWaits_IsRefusedAsBusy()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, "req-1", "run bun test", [new PermissionOption("once", "Allow once", "allow_once")]));
        await Wait.Until(() => w.App.Events("PermissionRequested").Count == 1, "the ask");

        var r = await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null);

        Assert.Equal((HttpStatusCode.Conflict, 0), (r.StatusCode, w.App.Events("ThreadArchived").Count));
    }

    [Fact]
    public async Task Archive_AThreadArchivedAlready_IsRefusedAndRecordsNothingMore()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var r = await t.ArchiveAs(t.W.Rosa);

        Assert.Equal((HttpStatusCode.Conflict, 1), (r.StatusCode, t.Archived.Count));
    }

    [Fact]
    public async Task Archive_AThreadThatIsNotDoneButIdle_IsAllowed()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 1, "the turn to end");

        var r = await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    // ---- an archived thread takes no more posts and never reopens ----

    [Fact]
    public async Task Reply_ToAnArchivedThread_IsRefusedSayingItIsArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var r = await t.W.Sam.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body = "it still rounds the tax per line", threadId = t.Thread });

        Assert.Equal((HttpStatusCode.Conflict, true), (r.StatusCode, (await Body(r)).GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task Reply_ToAnArchivedThread_IsNotStored()
    {
        await using var t = await RosaArchivedHerDoneThread();

        await t.W.Sam.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body = "it still rounds the tax per line", threadId = t.Thread });

        Assert.Equal(0, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@Thread AND body LIKE 'it still%'", new { t.Thread }));
    }

    [Fact]
    public async Task Edit_OfAPostInAnArchivedThread_IsRefusedSayingItIsArchived()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");
        var thread = Id(await w.Rosa.Post(w.Channel, "@reviewer please fix the rounding"));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);
        var reply = Id(await w.Sam.Post(w.Channel, "@reviewer and the refunds", thread));
        await w.Reviewer.NextDelivery();
        await w.Reviewer.End(thread);
        await Wait.Until(() => w.App.Events("TurnEnded").Count == 2, "the second turn to end");
        (await w.Rosa.Http.PostAsync($"/api/threads/{thread}/archive", null)).EnsureSuccessStatusCode();

        var r = await w.Sam.Http.PutAsJsonAsync($"/api/posts/{reply}", new { body = "@reviewer and the partial refunds" });

        Assert.Equal((HttpStatusCode.Conflict, true), (r.StatusCode, (await Body(r)).GetProperty("archived").GetBoolean()));
    }

    [Fact]
    public async Task Reopen_AnArchivedThread_IsRefusedAndRecordsNoThreadReopened()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var r = await t.W.Rosa.Http.PostAsync($"/api/threads/{t.Thread}/reopen", null);

        Assert.Equal((HttpStatusCode.Conflict, 0), (r.StatusCode, t.W.App.Events("ThreadReopened").Count));
    }

    // ---- where it shows ----

    [Fact]
    public async Task ThreadStatus_OfAnArchivedThread_IsArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();

        Assert.Equal("archived", State(await Thread(t.W.Rosa, t.W.Channel, t.Thread, archived: true)));
    }

    [Fact]
    public async Task ThreadSummary_OfAnArchivedThread_SaysWhoArchivedItAndWhy()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var archived = (await Thread(t.W.Sam, t.W.Channel, t.Thread, archived: true)).GetProperty("archived");

        Assert.Equal((t.W.Rosa.Id, "person"), (archived.GetProperty("by").GetInt64(), archived.GetProperty("why").GetString()));
    }

    [Fact]
    public async Task ThreadSummary_OfADoneThread_SaysWhenItWouldBeArchived()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var thread = await Thread(t.W.Rosa, t.W.Channel, t.Thread);

        Assert.Equal(thread.GetProperty("resolvedAt").GetInt64() + 7 * 24 * 3600 * 1000L, thread.GetProperty("archivesAt").GetInt64());
    }

    [Fact]
    public async Task ThreadList_AfterArchiving_ListsItNoMore()
    {
        await using var t = await RosaArchivedHerDoneThread();

        Assert.DoesNotContain(t.Thread, (await Listed(t.W.Sam, t.W.Channel)).Select(RootId));
    }

    [Fact]
    public async Task ThreadList_AfterArchiving_CountsItUnderArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var channel = (await Json(await t.W.Sam.Http.GetAsync("/api/thread-list"))).EnumerateArray().Single(c => c.GetProperty("channelId").GetInt64() == t.W.Channel);

        Assert.Equal((0, 1), (channel.GetProperty("total").GetInt32(), channel.GetProperty("archived").GetInt32()));
    }

    [Fact]
    public async Task ChannelThreads_LeaveOutArchivedThreads()
    {
        await using var t = await RosaArchivedHerDoneThread();

        Assert.Empty(await Threads(t.W.Sam, t.W.Channel));
    }

    [Fact]
    public async Task ChannelThreads_Archived_ListOnlyArchivedThreads()
    {
        await using var t = await RosaArchivedHerDoneThread();
        var open = Id(await t.W.Rosa.Post(t.W.Channel, "@reviewer and the refunds?"));
        await t.W.Reviewer.NextDelivery();

        var archived = (await Json(await t.W.Sam.Http.GetAsync($"/api/channels/{t.W.Channel}/threads?archived=true"))).EnumerateArray().Select(RootId).ToArray();

        Assert.Equal([t.Thread], archived);
    }

    // ---- its history stays ----

    [Fact]
    public async Task ArchivedThread_StillOpens_WithEveryReply()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var thread = await Json(await t.W.Sam.Http.GetAsync($"/api/threads/{t.Thread}"));

        Assert.Contains(thread.GetProperty("replies").EnumerateArray(), p => p.GetProperty("body").GetString() == "The tax rounds per line; it now rounds the total.");
    }

    [Fact]
    public async Task Search_FindsAnArchivedThread_MarkedArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var found = await Json(await t.W.Sam.Http.GetAsync("/api/search?q=rounding"));

        var thread = found.GetProperty("threads").GetProperty("items").EnumerateArray().Single(x => RootId(x) == t.Thread);
        Assert.True(thread.GetProperty("archived").GetBoolean());
    }

    [Fact]
    public async Task Search_FindsAnArchivedThreadsOutcome_MarkedArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();

        var found = await Json(await t.W.Sam.Http.GetAsync("/api/search?q=rounding"));

        Assert.True(found.GetProperty("outcomes").GetProperty("items").EnumerateArray().Single().GetProperty("archived").GetBoolean());
    }

    [Fact]
    public async Task Search_OfAThreadNotArchived_DoesNotMarkItArchived()
    {
        await using var t = await ReviewerResolvedRosasThread();

        var found = await Json(await t.W.Sam.Http.GetAsync("/api/search?q=rounding"));

        Assert.False(found.GetProperty("threads").GetProperty("items").EnumerateArray().Single().GetProperty("archived").GetBoolean());
    }

    [Fact]
    public async Task CoworkSearch_ByAnAgent_FindsAnArchivedThreadAndSaysItIsArchived()
    {
        await using var t = await RosaArchivedHerDoneThread();
        var other = Id(await t.W.Sam.Post(t.W.Channel, "@reviewer what did we do about rounding?"));
        await t.W.Reviewer.NextDelivery();

        var (text, error) = await McpCall.Tool(t.W.App, t.W.Reviewer.Token, "cowork_search", new { query = "rounding" }, other);

        Assert.False(error);
        Assert.Contains($"thread {t.Thread} in #checkout-app, archived", text);
    }

    [Fact]
    public async Task CoworkReadChannel_ByAnAgent_StillReadsAnArchivedThread()
    {
        await using var t = await RosaArchivedHerDoneThread();
        var other = Id(await t.W.Sam.Post(t.W.Channel, "@reviewer what did we do about rounding?"));
        await t.W.Reviewer.NextDelivery();

        var (text, error) = await McpCall.Tool(t.W.App, t.W.Reviewer.Token, "cowork_read_channel", new { threadId = t.Thread }, other);

        Assert.False(error);
        Assert.Contains("The tax rounds per line; it now rounds the total.", text);
    }

    // ---- its tasks are over ----

    [Fact]
    public async Task TaskStates_AfterArchiving_SayTheThreadsTasksAreOver()
    {
        await using var t = await RosaArchivedHerDoneThread();

        Assert.Equal("over", TaskState(t));
    }

    [Fact]
    public async Task TaskStates_ALaterThreadReopened_NeverBringsAnArchivedThreadsTasksBack()
    {
        await using var t = await RosaArchivedHerDoneThread();

        t.W.App.Services.GetRequiredService<IEventStore>().Append([new NewEvent($"thread-{t.Thread}", "ThreadReopened", new { threadId = t.Thread }, t.W.Rosa.Id)]);

        Assert.Equal("over", TaskState(t));
    }

    static string? TaskState(ADoneThread t) =>
        t.W.App.Sql().ExecuteScalar<string>("SELECT state FROM tasks WHERE thread_id=@Thread AND agent_id=@a", new { t.Thread, a = t.W.Reviewer.AgentId });

    /// <summary>One thread as a channel's threads (or its archived threads) describe it to <paramref name="who"/>.</summary>
    static async Task<JsonElement> Thread(Person who, long channel, long root, bool archived = false) =>
        (await Json(await who.Http.GetAsync($"/api/channels/{channel}/threads" + (archived ? "?archived=true" : "")))).EnumerateArray().First(t => RootId(t) == root);
}
