using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using static CoWork.Server.Tests.Conversation.ThreadQueries;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A thread's title: the first words of its post until someone names it; its outcome names it only if nobody has; and the title shows
/// everywhere the thread does (the feed's post, the thread, All threads, search, the audit).</summary>
public class ThreadTitleTests
{
    const string RosasQuestion = "@reviewer why is the refund total a cent out on large orders?";

    /// <summary>Checkout app (see <see cref="ProjectWorld"/>) with reviewer taking work from the project's members.</summary>
    static Task<ProjectWorld> CheckoutApp() => ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

    /// <summary><paramref name="who"/> asks reviewer in #checkout-app; the thread's root once reviewer has it.</summary>
    static async Task<long> Ask(ProjectWorld w, Person who, string question)
    {
        var root = Id(await who.Post(w.Channel, question));
        await w.Reviewer.NextDelivery();
        return root;
    }

    static Task<HttpResponseMessage> Rename(Person who, long root, string title) => who.Http.PutAsJsonAsync($"/api/threads/{root}/title", new { title });

    /// <summary>Rosa asked reviewer and Sam, who has never written in the thread, named it "  Refunds   a cent out ".</summary>
    static async Task<(ProjectWorld W, long Root)> SamNamedRosasThread()
    {
        var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);
        (await Rename(w.Sam, root, "  Refunds   a cent out ")).EnsureSuccessStatusCode();
        return (w, root);
    }

    /// <summary>Rosa asked reviewer, and reviewer resolved the thread nobody named with the outcome "roundTax rounds to the cent".</summary>
    static async Task<(ProjectWorld W, long Root)> AThreadTitledByItsOutcome()
    {
        var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, "@reviewer what does roundTax do?");
        await Resolve(w.App, w.Reviewer, root, "roundTax rounds to the cent");
        return (w, root);
    }

    [Theory]
    [InlineData("@reviewer what does the tax step do with refunds in January and February?", "What does the tax step do with refunds…")]
    [InlineData("@reviewer, why is the total a cent out?", "Why is the total a cent out?")]
    [InlineData("Can @reviewer look at this", "Can look at this")]
    [InlineData("@reviewer", "Untitled thread")]
    [InlineData("supercalifragilisticexpialidocious-and-then-some-more-words-that-never-stop-anywhere-at-all", "Supercalifragilisticexpialidocious-and-then-some-more-words…")]
    public void AutoTitle_OfAThreadNobodyNamed_IsTheFirstWordsOfItsPostWithoutMentions(string body, string title) =>
        Assert.Equal(title, ThreadList.AutoTitle(body));

    [Fact]
    public async Task Title_OfANewThread_IsTheFirstWordsOfItsPost()
    {
        await using var w = await CheckoutApp();

        var root = await Ask(w, w.Rosa, RosasQuestion);

        Assert.Equal(("Why is the refund total a cent out…", "words"), TitleAndWhence(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task RenameThread_BySomeoneOutsideItsChannel_IsNotFound()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);

        var r = await Rename(w.Jo, root, "Jo's name");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RenameThread_ToNothingButSpaces_IsRefused()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);

        var r = await Rename(w.Rosa, root, "   ");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task RenameThread_ToMoreThan120Characters_IsRefused()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);

        var r = await Rename(w.Rosa, root, new string('x', 121));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    /// <summary>Anyone who may post in the thread may rename it; Sam has never written in it.</summary>
    [Fact]
    public async Task Thread_ForSomeoneWhoMayPostInIt_SaysTheyMayRenameIt()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);

        var thread = await Json(await w.Sam.Http.GetAsync($"/api/threads/{root}"));

        Assert.True(thread.GetProperty("canRename").GetBoolean());
    }

    [Fact]
    public async Task RenameThread_BySomeoneWhoNeverWroteInIt_NamesItWithItsSpacesTidied()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);

        var named = await Json(await Rename(w.Sam, root, "  Refunds   a cent out "));

        Assert.Equal(("Refunds a cent out", "renamed"), TitleAndWhence(named));
    }

    /// <summary>The browser hears the new title with the thread, and on the post's "N replies" chip.</summary>
    [Fact]
    public async Task RenameThread_TellsBrowsersTheThreadsAndThePostsNewTitle()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, RosasQuestion);
        var heard = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = w.Rosa.Hub();
        hub.On<JsonElement>("thread-updated", p => { if (p.GetProperty("thread").GetProperty("titleFrom").GetString() == "renamed") heard.TrySetResult(p); });
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", w.Channel);          // a round trip: the server has put the browser in its channels' groups

        (await Rename(w.Sam, root, "  Refunds   a cent out ")).EnsureSuccessStatusCode();

        var live = await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(("Refunds a cent out", "Refunds a cent out"), (live.GetProperty("thread").GetProperty("title").GetString(), live.GetProperty("post").GetProperty("threadTitle").GetString()));
    }

    [Fact]
    public async Task RenameThread_ShowsTheNameOnThePostInTheFeed()
    {
        var (w, root) = await SamNamedRosasThread();
        await using var _w = w;

        var feed = await Json(await w.Rosa.Http.GetAsync($"/api/channels/{w.Channel}/posts"));

        Assert.Equal("Refunds a cent out", feed.EnumerateArray().First(p => Id(p) == root).GetProperty("threadTitle").GetString());
    }

    [Fact]
    public async Task RenameThread_ShowsTheNameInTheThread()
    {
        var (w, root) = await SamNamedRosasThread();
        await using var _w = w;

        var thread = await Json(await w.Rosa.Http.GetAsync($"/api/threads/{root}"));

        Assert.Equal("Refunds a cent out", thread.GetProperty("thread").GetProperty("title").GetString());
    }

    [Fact]
    public async Task RenameThread_RecordsWhoNamedItAndTheName()
    {
        var (w, root) = await SamNamedRosasThread();
        await using var _w = w;

        using var c = w.App.Sql();
        var e = c.QueryFirst<(long? Actor, string Data)>("SELECT actor_id, data FROM events WHERE type='ThreadRenamed' AND stream_id=@s", new { s = $"thread-{root}" });

        Assert.Equal(w.Sam.Id, e.Actor);
        Assert.Contains("\"title\":\"Refunds a cent out\"", e.Data);
    }

    [Fact]
    public async Task RenameThread_SaysWhoRenamedItInTheAudit()
    {
        var (w, _) = await SamNamedRosasThread();
        await using var _w = w;

        await Wait.Until(() => AuditSays(w.Alex, "Sam renamed a thread in #checkout-app to “Refunds a cent out”."), "the audit line");
    }

    [Fact]
    public async Task Search_ForARenamedThreadsName_FindsItUnderItsName()
    {
        var (w, root) = await SamNamedRosasThread();
        await using var _w = w;

        await Wait.Until(async () => (await Json(await w.Rosa.Http.GetAsync("/api/search?q=cent+out"))).GetProperty("threads").GetProperty("items").EnumerateArray()
            .Any(h => RootId(h) == root && Title(h) == "Refunds a cent out"), "search to find the thread by its name");
    }

    /// <summary>The outcome is the outcome card's; the name stays.</summary>
    [Fact]
    public async Task ResolveThread_AfterItWasNamed_KeepsItsName()
    {
        var (w, root) = await SamNamedRosasThread();
        await using var _w = w;

        await Resolve(w.App, w.Reviewer, root, "Tax rounds per line, not per order");

        Assert.Equal(("Refunds a cent out", "renamed"), TitleAndWhence(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task ResolveThread_NobodyNamed_TakesItsOutcomesTitle()
    {
        await using var w = await CheckoutApp();
        var root = await Ask(w, w.Rosa, "@reviewer what does roundTax do?");

        await Resolve(w.App, w.Reviewer, root, "roundTax rounds to the cent");

        Assert.Equal(("roundTax rounds to the cent", "outcome"), TitleAndWhence(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task ReopenThread_TitledByItsOutcome_KeepsTheTitle()
    {
        var (w, root) = await AThreadTitledByItsOutcome();
        await using var _w = w;

        (await w.Rosa.Http.PostAsJsonAsync($"/api/threads/{root}/reopen", new { })).EnsureSuccessStatusCode();

        Assert.Equal("roundTax rounds to the cent", Title(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task RenameThread_TitledByItsOutcome_NamesIt()
    {
        var (w, root) = await AThreadTitledByItsOutcome();
        await using var _w = w;
        (await w.Rosa.Http.PostAsJsonAsync($"/api/threads/{root}/reopen", new { })).EnsureSuccessStatusCode();

        (await Rename(w.Rosa, root, "Rounding to the cent")).EnsureSuccessStatusCode();

        Assert.Equal(("Rounding to the cent", "renamed"), TitleAndWhence(await Thread(w.Rosa, w.Channel, root)));
    }

    [Fact]
    public async Task Search_ForTheNameOfAThreadNamedAfterItsOutcome_FindsItUnderItsName()
    {
        var (w, root) = await AThreadTitledByItsOutcome();
        await using var _w = w;
        (await w.Rosa.Http.PostAsJsonAsync($"/api/threads/{root}/reopen", new { })).EnsureSuccessStatusCode();
        (await Rename(w.Rosa, root, "Rounding to the cent")).EnsureSuccessStatusCode();

        var hits = (await Json(await w.Rosa.Http.GetAsync("/api/search?q=rounding+cent"))).GetProperty("threads").GetProperty("items").EnumerateArray().ToList();

        Assert.Contains(hits, h => RootId(h) == root && Title(h) == "Rounding to the cent");
    }
}
