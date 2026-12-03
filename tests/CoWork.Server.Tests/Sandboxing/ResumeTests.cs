using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A reply to a thread whose sandbox was suspended resumes the same sandbox, on its volume. That volume (its branch and the harness session) stays
/// on the pool it ran on, so resuming means going back to that pool: with two pools, a resume waits for its own pool (offline or full) rather than
/// starting afresh elsewhere; a new sandbox, or one whose volume was deleted, still goes to any pool with room.
/// </summary>
public class ResumeTests
{
    /// <summary>Rosa's thread ran a sandbox on pool-01 (the only pool then) and it was suspended: its volume is on pool-01.</summary>
    static async Task<SandboxSpec> AStoppedSandboxOnPool01(TeamAgentWorld w, bool resolveTheThread = false)
    {
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher read src/tax.ts");
        await using (box)
        {
            if (resolveTheThread) await Resolve(w, spec.ThreadToken, thread);
            await box.End();
        }
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
        await w.Suspended(spec);
        return spec;
    }

    /// <summary>The agent calls cowork_resolve_thread from inside its sandbox and the thread is done.</summary>
    static async Task Resolve(TeamAgentWorld w, string token, long thread)
    {
        var (_, error) = await McpCall.Tool(w.App, token, "cowork_resolve_thread", new { summary = "Done: tax rounds to cents" });
        Assert.False(error);
        await Wait.Until(() => w.Scalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@thread", new { thread }) is not null, "the thread to be done");
    }

    static Task ReplyFromRosa(TeamAgentWorld w, SandboxSpec stopped) => w.Rosa.Post(w.Channel, "@researcher what was the function called?", stopped.ThreadId);

    /// <summary>Rosa replies to her thread with a suspended sandbox, the pool resumes it and its runner connects with the new thread token.</summary>
    static async Task<FakeSandbox> AResumedSandbox(TeamAgentWorld w)
    {
        var stopped = await AStoppedSandboxOnPool01(w);
        await ReplyFromRosa(w, stopped);
        return await w.Start((await w.Pool.Next<ResumeSandbox>()).Spec);
    }

    static string StateOf(TeamAgentWorld w, SandboxSpec spec) =>
        w.Scalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(spec.SandboxId) })!;

    static JsonElement LatestCard(TeamAgentWorld w) => w.Card(w.Scalar<long>("SELECT MAX(id) FROM posts WHERE kind='sandbox'"));

    [Fact]
    public async Task Reply_ToAThreadWithASuspendedSandbox_AsksThePoolToResumeTheSameSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w);

        await ReplyFromRosa(w, stopped);

        Assert.Equal(stopped.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
    }

    [Fact]
    public async Task Resume_TheRunnerGetsTheReplyThatWaited()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);

        Assert.Contains("what was the function called?", (await again.NextDelivery()).Text);
    }

    [Fact]
    public async Task Resume_RecordsTheSandboxResumed()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);
        await again.NextDelivery();

        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM events WHERE type='SandboxResumed'"));
    }

    [Fact]
    public async Task Resume_PostsASecondCardSayingItIsResuming()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);
        await again.NextDelivery();

        Assert.Equal(new[] { "Starting a sandbox", "Resuming the sandbox" }, w.App.Sql().Query<string>("SELECT body FROM posts WHERE kind='sandbox' ORDER BY id"));
    }

    [Fact]
    public async Task Resume_KeepsOneSandboxForTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);
        await again.NextDelivery();

        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM sandboxes"));
    }

    [Fact]
    public async Task ResumeCard_IsMarkedAsAResume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);
        await again.NextDelivery();

        Assert.True(LatestCard(w).GetProperty("resume").GetBoolean());
    }

    [Fact]
    public async Task ResumeCard_SaysItResumedFromTheSandboxTemplateOnItsWorkspace()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var again = await AResumedSandbox(w);
        await again.NextDelivery();

        Assert.StartsWith("Resumed the sandbox from `cowork-sandbox-opencode:2.4.1` on its workspace", TeamAgentWorld.Step(LatestCard(w), "container"));
    }

    [Fact]
    public async Task A_reply_resumes_a_stopped_sandbox_on_the_pool_with_its_volume_even_when_another_pool_has_more_room()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 2);
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);

        await ReplyFromRosa(w, stopped);

        Assert.Equal(stopped.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_resume_waits_while_the_pool_with_its_volume_is_offline_instead_of_starting_on_another_pool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();

        await ReplyFromRosa(w, stopped);

        Assert.Equal("waiting", StateOf(w, stopped));
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_resume_waiting_for_an_offline_pool_says_which_pool_it_waits_for()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();

        await ReplyFromRosa(w, stopped);

        Assert.Equal("Waiting for pool-01 to come back online, 1st in line", PoolStepOfTheLatestCardIn(w, stopped));
    }

    [Fact]
    public async Task A_resume_waiting_for_a_full_pool_says_which_pool_it_waits_for()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 1);
        var stopped = await AStoppedSandboxOnPool01(w);
        await w.Sam.Post(w.Channel, "@researcher look at refunds");          // takes pool-01's only slot
        await w.Pool.Next<CreateSandbox>();
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);

        await ReplyFromRosa(w, stopped);

        Assert.Equal("Waiting for room on pool-01 (1 of 1 busy), 1st in line", PoolStepOfTheLatestCardIn(w, stopped));
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_resume_waiting_for_its_pool_goes_there_when_the_pool_comes_back()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();
        await ReplyFromRosa(w, stopped);

        await w.Pool.ComeBack();

        Assert.Equal(stopped.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_new_sandbox_starts_on_another_pool_while_an_older_resume_waits_for_its_offline_pool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();
        await ReplyFromRosa(w, stopped);

        var samsThread = (await w.Sam.Post(w.Channel, "@researcher look at refunds")).GetProperty("id").GetInt64();

        Assert.Equal(samsThread, (await pool02.Next<CreateSandbox>()).Spec.ThreadId);
    }

    [Fact]
    public async Task A_sandbox_whose_volume_was_deleted_starts_afresh_on_any_pool_with_room()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var stopped = await AStoppedSandboxOnPool01(w, resolveTheThread: true);
        await w.App.Services.GetRequiredService<Sandboxes>().Retire(0);
        await w.Pool.Report((await w.Pool.Next<DeleteSandbox>()).SandboxId, SandboxStates.Deleted);
        await Wait.Until(() => StateOf(w, stopped) == "deleted", "the volume to be deleted");
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();

        await ReplyFromRosa(w, stopped);

        Assert.Equal(stopped.SandboxId, (await pool02.Next<CreateSandbox>()).Spec.SandboxId);
    }

    /// <summary>The pool step of the latest sandbox card in the stopped sandbox's thread (Sam's thread may have a card of its own).</summary>
    static string PoolStepOfTheLatestCardIn(TeamAgentWorld w, SandboxSpec spec) =>
        TeamAgentWorld.Step(w.Card(w.Scalar<long>("SELECT MAX(id) FROM posts WHERE kind='sandbox' AND thread_id=@t", new { t = spec.ThreadId })), "pool");
}
