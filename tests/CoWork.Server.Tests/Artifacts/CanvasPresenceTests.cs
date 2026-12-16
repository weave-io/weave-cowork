using Dapper;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Presence in a thread's canvases (writing together, slice 1): who has which canvas open and where, carried by the app hub to those who
/// see the thread, kept in memory and never recorded; and "bring everyone here".</summary>
public class CanvasPresenceTests
{
    /// <summary>Rosa's thread with researcher and its plan "Q1 launch" (canvas 1); Rosa's and Sam's browsers connected, and Kim, who isn't in
    /// the checkout-app project and so can't see the thread. Sam's browser hears the thread's presence.</summary>
    sealed class World : IAsyncDisposable
    {
        readonly System.Threading.Channels.Channel<JsonElement> _samHears = System.Threading.Channels.Channel.CreateUnbounded<JsonElement>();
        readonly System.Threading.Channels.Channel<JsonElement> _samIsAsked = System.Threading.Channels.Channel.CreateUnbounded<JsonElement>();
        public ResearcherThread T { get; private init; } = null!;
        public HubConnection RosasBrowser { get; private init; } = null!;
        public HubConnection SamsBrowser { get; private init; } = null!;
        public HubConnection KimsBrowser { get; private init; } = null!;
        public long Thread => T.Thread;
        public const string Plan = "plan:1";

        public static async Task<World> RosasPlanWithRosaAndSamConnected()
        {
            var t = await PlanThread.AQ1LaunchPlanInRosasThread();
            var kim = await t.W.App.Join(t.W.Alex, "kim", "Kim");
            var w = new World { T = t, RosasBrowser = t.W.Rosa.Hub(), SamsBrowser = t.W.Sam.Hub(), KimsBrowser = kim.Hub() };
            w.SamsBrowser.On<JsonElement>("canvas-presence", p => w._samHears.Writer.TryWrite(p));
            w.SamsBrowser.On<JsonElement>("follow-me", p => w._samIsAsked.Writer.TryWrite(p));
            await w.RosasBrowser.StartAsync(); await w.SamsBrowser.StartAsync(); await w.KimsBrowser.StartAsync();
            return w;
        }

        public Task RosaIsAt(double scroll, long? following = null) =>
            RosasBrowser.InvokeAsync("Where", Thread, Plan, JsonSerializer.SerializeToElement(new { scroll }), following);

        /// <summary>The next presence of Rosa's thread Sam's browser hears.</summary>
        public async Task<JsonElement> NextSamHears()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                var p = await _samHears.Reader.ReadAsync(cts.Token);
                if (p.GetProperty("threadId").GetInt64() == Thread) return p;
            }
        }

        public async Task<JsonElement> NextSamIsAsked()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await _samIsAsked.Reader.ReadAsync(cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await RosasBrowser.DisposeAsync(); await SamsBrowser.DisposeAsync(); await KimsBrowser.DisposeAsync();
            await T.DisposeAsync();
        }
    }

    static long[] Members(JsonElement presence) => presence.GetProperty("members").EnumerateArray().Select(m => m.GetProperty("memberId").GetInt64()).ToArray();

    [Fact]
    public async Task Where_SomeoneOpensACanvas_TellsEveryoneWhoSeesTheThreadWhereTheyAre()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await w.RosaIsAt(0.4);

        var rosa = Assert.Single((await w.NextSamHears()).GetProperty("members").EnumerateArray());
        Assert.Equal((w.T.W.Rosa.Id, World.Plan, 0.4), (rosa.GetProperty("memberId").GetInt64(), rosa.GetProperty("tab").GetString(), rosa.GetProperty("position").GetProperty("scroll").GetDouble()));
    }

    [Fact]
    public async Task Where_NumbersEachPresenceAfterTheOneBefore_SoABrowserCanTellAnOlderOneThatArrivesLate()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.RosaIsAt(0.4);
        var before = (await w.NextSamHears()).GetProperty("sequence").GetInt64();

        await w.RosaIsAt(0.5);

        Assert.True((await w.NextSamHears()).GetProperty("sequence").GetInt64() > before);
    }

    [Fact]
    public async Task Presence_IsNumberedAsTheLastPresenceSent()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.RosaIsAt(0.4);
        var sent = (await w.NextSamHears()).GetProperty("sequence").GetInt64();

        var asked = await w.SamsBrowser.InvokeAsync<JsonElement>("Presence", w.Thread);

        Assert.Equal(sent, asked.GetProperty("sequence").GetInt64());
    }

    [Fact]
    public async Task Where_WithNoTab_TakesThemOutOfTheThreadsCanvases()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.RosaIsAt(0.4);
        await w.NextSamHears();

        await w.RosasBrowser.InvokeAsync("Where", w.Thread, null, null, null);

        Assert.Empty(Members(await w.NextSamHears()));
    }

    [Fact]
    public async Task Disconnecting_TakesThemOutOfTheThreadsCanvases()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.RosaIsAt(0.4);
        await w.NextSamHears();

        await w.RosasBrowser.StopAsync();

        Assert.Empty(Members(await w.NextSamHears()));
    }

    [Fact]
    public async Task Where_SaysWhomTheyFollow()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await w.RosaIsAt(0.4, following: w.T.W.Sam.Id);

        Assert.Equal(w.T.W.Sam.Id, Assert.Single((await w.NextSamHears()).GetProperty("members").EnumerateArray()).GetProperty("following").GetInt64());
    }

    [Fact]
    public async Task Where_BySomeoneWhoCantSeeTheThread_IsRefused()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await Assert.ThrowsAsync<HubException>(() => w.KimsBrowser.InvokeAsync("Where", w.Thread, World.Plan, null, null));
    }

    [Fact]
    public async Task Where_OnACanvasOfAnotherThread_IsRefused()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.InvokeAsync("Where", w.Thread, "plan:99", null, null));
    }

    [Fact]
    public async Task Where_WithAPositionOverFourKilobytes_IsRefused()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        var huge = JsonSerializer.SerializeToElement(new { text = new string('x', 5000) });

        await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.InvokeAsync("Where", w.Thread, World.Plan, huge, null));
    }

    [Fact]
    public async Task Presence_WhenAsked_SaysWhoIsInTheThreadsCanvasesNow()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.RosaIsAt(0.4);

        var now = await w.SamsBrowser.InvokeAsync<JsonElement>("Presence", w.Thread);

        Assert.Equal([w.T.W.Rosa.Id], Members(now));
    }

    [Fact]
    public async Task Presence_ForSomeoneWhoCantSeeTheThread_IsRefused()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await Assert.ThrowsAsync<HubException>(() => w.KimsBrowser.InvokeAsync<JsonElement>("Presence", w.Thread));
    }

    [Fact]
    public async Task Presence_IsNeverRecorded()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        var before = w.T.W.App.Sql().ExecuteScalar<long>("SELECT COUNT(*) FROM events");

        await w.RosaIsAt(0.4);
        await w.NextSamHears();

        Assert.Equal(before, w.T.W.App.Sql().ExecuteScalar<long>("SELECT COUNT(*) FROM events"));
    }

    [Fact]
    public async Task FollowMe_AsksThePeopleInTheThreadsCanvasesToFollow()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();
        await w.SamsBrowser.InvokeAsync("Where", w.Thread, World.Plan, null, null);

        await w.RosasBrowser.InvokeAsync("FollowMe", w.Thread, true);

        var asked = await w.NextSamIsAsked();
        Assert.Equal((w.T.W.Rosa.Id, true), (asked.GetProperty("memberId").GetInt64(), asked.GetProperty("on").GetBoolean()));
    }

    [Fact]
    public async Task FollowMe_BySomeoneWhoCantSeeTheThread_IsRefused()
    {
        await using var w = await World.RosasPlanWithRosaAndSamConnected();

        await Assert.ThrowsAsync<HubException>(() => w.KimsBrowser.InvokeAsync("FollowMe", w.Thread, true));
    }
}
