using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A pool that goes away (mockups/cowork/pool-offline.html, brief 1.1). For a grace period nothing changes: a pool or server restart comes back
/// inside it. After it, the pool is offline: its sandboxes are `offline`, the turn it interrupted goes back in line without using up its one
/// retry, and the thread waits for that pool, which has the sandbox's workspace. Admins are told when no pool is online. Removing a pool makes
/// its sandboxes `lost`; anyone in the thread can start afresh. The clock is passed in (<see cref="Sandboxes.CheckPools"/>), never waited on.
/// </summary>
public class PoolOfflineTests
{
    static readonly long PastTheGrace = (long)Sandboxes.PoolGrace.TotalMilliseconds + 1_000;

    /// <summary>Rosa asks the researcher; its sandbox runs on pool-01 and the runner inside has her message: a turn is in flight.</summary>
    static async Task<(long Thread, SandboxSpec Spec, FakeSandbox Box)> ATurnInFlight(TeamAgentWorld w, string text = "@researcher compare the refund totals")
    {
        var (thread, create) = await w.Ask(w.Rosa, text);
        var box = await w.Start(create.Spec);
        await box.NextDelivery();
        return (thread, create.Spec, box);
    }

    /// <summary>pool-01's process stops: the runner inside loses its way out, then the pool's own connection closes.</summary>
    static async Task ThePoolStops(TeamAgentWorld w, FakeSandbox box)
    {
        await box.DisposeAsync();
        await w.Pool.GoOffline();
    }

    /// <summary>The runner inside pool-01's sandbox drops while the pool stays connected. Its connection closing returns before the server's
    /// hub has seen it go, so this waits until the server counts the runner as gone; only then can the grace period be passed for it.</summary>
    static async Task TheRunnerInsideStops(TeamAgentWorld w, FakeSandbox box)
    {
        await box.DisposeAsync();
        var sandboxId = Sandboxes.Parse(box.Spec.SandboxId);
        var runners = w.App.Services.GetRequiredService<SandboxRegistry>();
        await Wait.Until(() => runners.GoneBefore(long.MaxValue).Any(g => g.SandboxId == sandboxId), "the server to see the runner go");
    }

    static Task TimePasses(TeamAgentWorld w, long ms) => w.App.Services.GetRequiredService<Sandboxes>().CheckPools(Db.Now() + ms);

    static async Task<SandboxSpec> ThePoolComesBackAndResumes(TeamAgentWorld w)
    {
        await w.Pool.ComeBack();
        var resume = await w.Pool.Next<ResumeSandbox>();
        await w.Pool.Report(resume.Spec.SandboxId, SandboxStates.Running);
        return resume.Spec;
    }

    static string State(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes")!;
    static JsonElement CurrentCard(TeamAgentWorld w) => w.Card(w.App.Sql().ExecuteScalar<long>("SELECT post_id FROM sandboxes"));
    static string? LastNotice(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<string?>("SELECT body FROM posts WHERE kind='notice' ORDER BY id DESC LIMIT 1");
    static string Text(DeliverMessage m) => m.Text[(m.Text.IndexOf('>') + 1)..m.Text.LastIndexOf("</cowork-message>", StringComparison.Ordinal)];

    // ---- the grace period ----

    [Fact]
    public async Task APoolGone_WithinTheGracePeriod_LeavesItsSandboxRunning()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, 5_000);

        Assert.Equal("running", State(w));
    }

    [Fact]
    public async Task APoolGone_WithinTheGracePeriod_LeavesTheTurnInFlightWithoutANotice()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, 5_000);

        Assert.Equal(1, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns"));
        Assert.Null(LastNotice(w));
    }

    [Fact]
    public async Task APoolGone_PastTheGracePeriod_MarksThePoolOffline()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        Assert.NotNull(w.App.Sql().ExecuteScalar<long?>("SELECT offline_since FROM pools"));
    }

    [Fact]
    public async Task APoolGone_PastTheGracePeriod_StopsTheTurnSayingThePoolWentOffline()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        Assert.Equal("researcher's turn stopped: pool-01 went offline. It runs again when pool-01 is back.", LastNotice(w));
    }

    [Fact]
    public async Task APoolGone_PastTheGracePeriod_TheThreadWaitsForThatPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        var status = ThreadStatus.Of(w.App.Sql(), thread)!;
        Assert.Equal(("waiting", "pool-01"), (status.State, status.WaitingFor));
    }

    [Fact]
    public async Task TheCard_WhileThePoolIsOffline_SaysThePoolIsOfflineAndWaitingForIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        Assert.Equal("pool-01 is offline · waiting for it", TeamAgentWorld.Step(CurrentCard(w), "pool"));
    }

    [Fact]
    public async Task APoolBackWithinTheGracePeriod_AfterARestart_ResumesTheSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);

        await w.Pool.ComeBack();

        Assert.Equal(spec.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }

    // ---- the pool comes back ----

    [Fact]
    public async Task ThePoolBack_TheInterruptedMessageReachesTheResumedSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        var resumed = await ThePoolComesBackAndResumes(w);
        await using var again = await FakeSandbox.Connect(w.App, resumed);

        Assert.Equal("@researcher compare the refund totals", Text(await again.NextDelivery()));
    }

    [Fact]
    public async Task ThePoolBack_TheWaitingCardSaysThePoolIsBack()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        await ThePoolComesBackAndResumes(w);

        Assert.StartsWith("pool-01 is back", TeamAgentWorld.Step(CurrentCard(w), "pool"));
    }

    [Fact]
    public async Task ThePoolBack_ThePoolIsNoLongerOffline()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        await w.Pool.ComeBack();

        Assert.Null(w.App.Sql().ExecuteScalar<long?>("SELECT offline_since FROM pools"));
    }

    [Fact]
    public async Task ATurnStoppedByThePoolGoingOffline_DoesNotUseUpItsOneRetry()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);
        var resumed = await ThePoolComesBackAndResumes(w);
        var again = await FakeSandbox.Connect(w.App, resumed);
        await again.NextDelivery();

        await again.DisposeAsync();                                                    // now the sandbox itself dies
        await w.Pool.Report(resumed.SandboxId, SandboxStates.Suspended, "its container stopped");
        await Wait.Until(() => LastNotice(w)?.Contains("unexpectedly") == true, "the notice");

        Assert.Equal("researcher's sandbox stopped unexpectedly. Trying again.", LastNotice(w));
    }

    [Fact]
    public async Task AReply_WhileThePoolIsOffline_ReachesTheSandboxAfterTheInterruptedMessage()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);
        await w.Sam.Post(w.Channel, "@researcher also check partial refunds.", thread);

        var resumed = await ThePoolComesBackAndResumes(w);
        await using var again = await FakeSandbox.Connect(w.App, resumed);
        await again.NextDelivery();
        await again.End();

        Assert.Equal("@researcher also check partial refunds.", Text(await again.NextDelivery()));
    }

    [Fact]
    public async Task AReply_WhileThePoolIsOffline_IsListedAsWaitingForTheAgent()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        var reply = (await w.Sam.Post(w.Channel, "@researcher also check partial refunds.", thread)).GetProperty("id").GetInt64();

        var agents = w.App.Services.GetRequiredService<ThreadViews>().ThreadAgentStatus(thread);
        var waiting = JsonSerializer.SerializeToElement(agents[0]).GetProperty("queuedPosts").EnumerateArray().Select(p => p.GetInt64());
        Assert.Contains(reply, waiting);
    }

    [Fact]
    public async Task ARunnerGone_WhileItsPoolStaysOnline_PastTheGracePeriod_IsTriedAgainAsAStoppedSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);

        await TheRunnerInsideStops(w, box);
        await TimePasses(w, PastTheGrace);

        Assert.Equal("researcher's sandbox stopped unexpectedly. Trying again.", LastNotice(w));
    }

    // ---- admins are told ----

    [Fact]
    public async Task Bootstrap_ForAnAdmin_WhenNoPoolIsOnlinePastTheGrace_SaysNoPoolIsOnline()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Pool.GoOffline();
        await TimePasses(w, PastTheGrace);

        var boot = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.True(boot.GetProperty("pools").GetProperty("noneOnline").GetBoolean());
    }

    [Fact]
    public async Task Bootstrap_ForAnAdmin_CountsTheThreadsWaitingForAnOfflinePool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);

        var boot = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal(1, boot.GetProperty("pools").GetProperty("waitingThreads").GetInt32());
    }

    [Fact]
    public async Task Bootstrap_ForSomeoneWhoIsntAnAdmin_SaysNothingAboutPools()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Pool.GoOffline();
        await TimePasses(w, PastTheGrace);

        var boot = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal(JsonValueKind.Null, boot.GetProperty("pools").ValueKind);
    }

    // ---- a pool removed: its sandboxes can't come back ----

    static async Task<(long Thread, SandboxSpec Spec)> AThreadWaitingForAnOfflinePool(TeamAgentWorld w)
    {
        var (thread, spec, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await TimePasses(w, PastTheGrace);
        return (thread, spec);
    }

    static async Task Remove(TeamAgentWorld w, FakePool pool) => (await w.Alex.Http.DeleteAsync($"/api/pools/{pool.PoolId}")).EnsureSuccessStatusCode();

    [Fact]
    public async Task RemovingAPool_MakesItsSandboxesLost()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AThreadWaitingForAnOfflinePool(w);

        await Remove(w, w.Pool);

        Assert.Equal("lost", State(w));
    }

    [Fact]
    public async Task RemovingAPool_TheWaitingCardSaysTheSandboxCantComeBack()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await AThreadWaitingForAnOfflinePool(w);

        await Remove(w, w.Pool);

        Assert.Equal("pool-01 was removed, so this sandbox can’t come back", TeamAgentWorld.Step(CurrentCard(w), "pool"));
    }

    [Fact]
    public async Task RemovingAPool_ThreadStatusSaysTheSandboxIsLost()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _) = await AThreadWaitingForAnOfflinePool(w);

        await Remove(w, w.Pool);

        Assert.Equal("lost", ThreadStatus.Of(w.App.Sql(), thread)!.State);
    }

    [Fact]
    public async Task AReply_ToALostSandbox_WaitsInsteadOfStartingAfresh()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, _) = await AThreadWaitingForAnOfflinePool(w);
        await Remove(w, w.Pool);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        await w.Sam.Post(w.Channel, "@researcher also check partial refunds.", thread);

        Assert.Equal("lost", State(w));
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task StartAfresh_StartsANewSandboxOnAnotherPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec) = await AThreadWaitingForAnOfflinePool(w);
        await Remove(w, w.Pool);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        (await w.Sam.Http.PostAsync($"/api/sandboxes/{Sandboxes.Parse(spec.SandboxId)}/afresh", null)).EnsureSuccessStatusCode();

        Assert.Equal(spec.SandboxId, (await pool02.Next<CreateSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task StartAfresh_SendsTheMessagesThatWereWaiting()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec) = await AThreadWaitingForAnOfflinePool(w);
        await Remove(w, w.Pool);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex);

        await w.Sam.Http.PostAsync($"/api/sandboxes/{Sandboxes.Parse(spec.SandboxId)}/afresh", null);
        var create = await pool02.Next<CreateSandbox>();
        await pool02.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using var box = await FakeSandbox.Connect(w.App, create.Spec);

        Assert.Equal("@researcher compare the refund totals", Text(await box.NextDelivery()));
    }

    [Fact]
    public async Task StartAfresh_BySomeoneOutsideTheThreadsChannel_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec) = await AThreadWaitingForAnOfflinePool(w);
        await Remove(w, w.Pool);
        var jo = await w.App.Join(w.Alex, "jo", "Jo");

        var r = await jo.Http.PostAsync($"/api/sandboxes/{Sandboxes.Parse(spec.SandboxId)}/afresh", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task StartAfresh_ForASandboxThatIsntLost_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, _) = await ATurnInFlight(w);

        var r = await w.Rosa.Http.PostAsync($"/api/sandboxes/{Sandboxes.Parse(spec.SandboxId)}/afresh", null);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    // ---- a resume that finds its workspace gone ----

    [Fact]
    public async Task AResume_ThatFindsItsWorkspaceGone_TheCardSaysItStartedAfresh()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, _, box) = await ATurnInFlight(w);
        await ThePoolStops(w, box);
        await w.Pool.ComeBack();
        var resume = await w.Pool.Next<ResumeSandbox>();

        await w.Pool.Report(resume.Spec.SandboxId, SandboxStates.Running, SandboxReasons.WorkspaceGone);
        await Wait.Until(() => TeamAgentWorld.StepState(CurrentCard(w), "workspace") == "warn", "the card");

        Assert.StartsWith("Its workspace was gone from pool-01", TeamAgentWorld.Step(CurrentCard(w), "workspace"));
    }
}
