using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>
/// A stopped sandbox's volume (its branch and the harness's session) stays on the pool it ran on, so resuming it means going back to that
/// pool. With two pools, a resume waits for its own pool (offline or full) rather than starting afresh elsewhere; a new sandbox, or one whose
/// volume was deleted, still goes to any pool with room.
/// </summary>
public class SandboxResumeTests
{
    static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done()) { if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException("timed out waiting for " + what); await Task.Delay(25); }
    }

    /// <summary>Rosa's thread ran a sandbox on pool-01 (the only pool then) and it was stopped: its volume is on pool-01.</summary>
    static async Task<SandboxSpec> AStoppedSandboxOnPool01(SandboxTests.World w, bool resolveTheThread = false)
    {
        var thread = (await w.Rosa.Post(w.Channel, "@researcher read src/tax.ts")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using (var box = await FakeSandbox.Connect(w.App, create.Spec))
        {
            await box.NextDelivery();
            if (resolveTheThread) await Resolve(w.App, create.Spec.ThreadToken, thread);
            await box.End();
        }
        await Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");
        await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 0);
        await w.Pool.Report((await w.Pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
        return create.Spec;
    }

    static async Task Resolve(TestApp app, string token, long thread)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var res = await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = "cowork_resolve_thread", arguments = new { summary = "Done: tax rounds to cents" } } });
        Assert.False((bool)JsonNode.Parse(await res.Content.ReadAsStringAsync())!["result"]!["isError"]!);
        await Until(() => app.Sql().ExecuteScalar<long?>("SELECT resolved_at FROM threads WHERE root_id=@thread", new { thread }) is not null, "the thread to be done");
    }

    static Task ReplyFromRosa(SandboxTests.World w, SandboxSpec stopped) => w.Rosa.Post(w.Channel, "@researcher what was the function called?", stopped.ThreadId);

    static string StateOf(SandboxTests.World w, SandboxSpec spec) =>
        w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(spec.SandboxId) })!;

    static string PoolStepOfTheLatestCard(SandboxTests.World w, SandboxSpec spec)
    {
        var meta = w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='sandbox' AND thread_id=@t ORDER BY id DESC LIMIT 1", new { t = spec.ThreadId })!;
        return JsonDocument.Parse(meta).RootElement.GetProperty("steps").EnumerateArray().First(s => s.GetProperty("key").GetString() == "pool").GetProperty("text").GetString()!;
    }

    [Fact]
    public async Task A_reply_resumes_a_stopped_sandbox_on_the_pool_with_its_volume_even_when_another_pool_has_more_room()
    {
        await using var w = await SandboxTests.Setup(slots: 2);
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);

        await ReplyFromRosa(w, stopped);

        Assert.Equal(stopped.SandboxId, (await w.Pool.Next<ResumeSandbox>()).Spec.SandboxId);
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_resume_waits_while_the_pool_with_its_volume_is_offline_instead_of_starting_on_another_pool()
    {
        await using var w = await SandboxTests.Setup();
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
        await using var w = await SandboxTests.Setup();
        var stopped = await AStoppedSandboxOnPool01(w);
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();

        await ReplyFromRosa(w, stopped);

        Assert.Equal("Waiting for pool-01 to come back online, 1st in line", PoolStepOfTheLatestCard(w, stopped));
    }

    [Fact]
    public async Task A_resume_waiting_for_a_full_pool_says_which_pool_it_waits_for()
    {
        await using var w = await SandboxTests.Setup(slots: 1);
        var stopped = await AStoppedSandboxOnPool01(w);
        await w.Sam.Post(w.Channel, "@researcher look at refunds");          // takes pool-01's only slot
        await w.Pool.Next<CreateSandbox>();
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);

        await ReplyFromRosa(w, stopped);

        Assert.Equal("Waiting for room on pool-01 (1 of 1 busy), 1st in line", PoolStepOfTheLatestCard(w, stopped));
        Assert.False(pool02.HasMore);
    }

    [Fact]
    public async Task A_resume_waiting_for_its_pool_goes_there_when_the_pool_comes_back()
    {
        await using var w = await SandboxTests.Setup();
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
        await using var w = await SandboxTests.Setup();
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
        await using var w = await SandboxTests.Setup();
        var stopped = await AStoppedSandboxOnPool01(w, resolveTheThread: true);
        await w.App.Services.GetRequiredService<Sandboxes>().Retire(0);
        await w.Pool.Report((await w.Pool.Next<DeleteSandbox>()).SandboxId, SandboxStates.Deleted);
        await Until(() => StateOf(w, stopped) == "deleted", "the volume to be deleted");
        await using var pool02 = await FakePool.Enrol(w.App, w.Alex, slots: 4);
        await w.Pool.GoOffline();

        await ReplyFromRosa(w, stopped);

        Assert.Equal(stopped.SandboxId, (await pool02.Next<CreateSandbox>()).Spec.SandboxId);
    }
}
