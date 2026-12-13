using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Canvases in a thread: every canvas a thread shows, artifacts included (from Artifacts' own events), which of them open by themselves
/// for whoever started the thread, and the live line telling everyone who sees the thread when one changes.</summary>
public class ThreadCanvasesTests
{
    static async Task<List<JsonElement>> CanvasesIn(ResearcherThread t, Person who) =>
        (await who.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{t.Thread}/canvases")).EnumerateArray().ToList();

    [Fact]
    public async Task Of_AThreadWithAPageAndAPlan_ListsBothByKind()
    {
        var (t, _) = await ArtifactWorld.APageShownInRosasThread();
        await using var __ = t;
        await OpenQ1Launch(t);

        var kinds = (await CanvasesIn(t, t.W.Sam)).Select(c => (c.GetProperty("kind").GetString(), c.GetProperty("id").GetInt64(), c.GetProperty("title").GetString()));

        Assert.Equal([("artifact", 1L, "Tax APIs compared"), ("plan", 1L, "Q1 launch")], kinds);
    }

    [Fact]
    public async Task Of_APlanAnAgentOpened_OpensForWhoeverStartedTheThread()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var plan = (await CanvasesIn(t, t.W.Sam)).Single();

        Assert.Equal(t.W.Rosa.Id, plan.GetProperty("opensFor").GetInt64());
    }

    [Fact]
    public async Task Of_AThreadThePersonCantSee_IsNotFound()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var lee = await t.W.App.Join(t.W.Alex, "lee", "Lee");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await lee.Http.GetAsync($"/api/threads/{t.Thread}/canvases")).StatusCode);
    }

    [Fact]
    public async Task Open_APlan_ReachesRosaLiveAsNewForHer()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan for the Q1 launch");
        var heard = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = t.W.Rosa.Hub();
        hub.On<JsonElement>("canvas-updated", p => heard.TrySetResult(p));
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", t.W.Channel);

        await OpenQ1Launch(t);

        var live = await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(("plan", 1L, true, t.W.Rosa.Id), (live.GetProperty("kind").GetString(), live.GetProperty("id").GetInt64(), live.GetProperty("fresh").GetBoolean(), live.GetProperty("opensFor").GetInt64()));
    }

    [Fact]
    public async Task Tick_ReachesSamLiveWithTheNewVersionAndNothingNew()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var heard = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = t.W.Sam.Hub();
        hub.On<JsonElement>("canvas-updated", p => { if (p.GetProperty("version").GetInt32() == 2) heard.TrySetResult(p); });
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", t.W.Channel);

        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var live = await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((t.W.Rosa.Id, false), (live.GetProperty("by").GetInt64(), live.GetProperty("fresh").GetBoolean()));
    }

    [Fact]
    public async Task Show_APageOnTheCanvas_ReachesRosaLiveAsNewForHer()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher a report I can share with finance");
        var heard = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var hub = t.W.Rosa.Hub();
        hub.On<JsonElement>("canvas-updated", p => heard.TrySetResult(p));
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", t.W.Channel);

        await ArtifactWorld.ShowPage(t);

        var live = await heard.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(("artifact", true, t.W.Rosa.Id), (live.GetProperty("kind").GetString(), live.GetProperty("fresh").GetBoolean(), live.GetProperty("opensFor").GetInt64()));
    }
}
