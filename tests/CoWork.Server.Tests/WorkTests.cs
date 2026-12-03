using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Brief 7, round 3: threads as work. CoWork's MCP tools (read a channel, search, resolve the thread) inside the agent's boundary,
/// a thread's status on its post and in the thread, outcomes in search, and a done thread's volume deleted after the retention time.</summary>
public class WorkTests
{
    static JsonElement? StatusOf(JsonElement post) => post.TryGetProperty("threadStatus", out var s) && s.ValueKind == JsonValueKind.Object ? s : null;

    [Fact]
    public async Task A_sandbox_resolving_its_thread_shows_the_outcome_everywhere()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        // what's said in the channel; and a private #leads researcher isn't in
        await w.Sam.Post(w.Channel, "Finance wants partial refunds by January. Our tax step rounds per line.");
        var leads = await w.Alex.Channel("leads", priv: true);
        await w.Alex.Post(leads, "The Q4 budget for refunds is 40k.");
        var thread = (await w.Rosa.Post(w.Channel, "@researcher what does finance want? Then resolve this.")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using var box = await FakeSandbox.Connect(w.App, create.Spec);
        await box.NextDelivery();
        var token = create.Spec.ThreadToken;

        var (guide, guideError) = await McpCall.Tool(w.App, token, "cowork_design_guide", new { });
        Assert.False(guideError);
        Assert.StartsWith("# Designing a page for CoWork", guide);           // the skill's text without its front matter
        Assert.Contains("/a/fonts/fonts.css", guide);
        // brief 10: cowork_show says up front that the file must be inside the workspace
        var show = (await McpCall.Send(w.App, token, "tools/list")).Body!["result"]!["tools"]!.AsArray().Single(t => (string)t!["name"]! == "cowork_show")!;
        Assert.StartsWith("Show people a file you wrote, as an artifact in this thread. It takes the file's path, not its content, and the file must be " +
            "inside your workspace (your working directory): first write it there with your file tool, for example reports/<name>/index.html, then call " +
            "this with that path. A file anywhere else, like /tmp, can't be shown.", (string)show["description"]!);

        // resolve: the outcome, the thread's status, search
        await box.Say("Finance wants partial refunds by January.");
        var (resolved, resErr) = await McpCall.Tool(w.App, token, "cowork_resolve_thread", new { title = "What finance wants", summary = "- Partial refunds by January.\n- The tax step rounds per line, so refunds drift by a cent." });
        Assert.False(resErr);
        Assert.Equal($"Thread {thread} is done: \"What finance wants\". The outcome shows on the post, in the thread and in search.", resolved);
        await box.End();
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
        using (var c = w.App.Sql())
        {
            var outcome = c.QueryFirst<(string Body, string Meta, long Author)>("SELECT body, meta, author_id FROM posts WHERE kind='outcome'");
            var meta = JsonDocument.Parse(outcome.Meta).RootElement;
            Assert.Equal(("What finance wants", w.ResearcherId), (outcome.Body, outcome.Author));
            Assert.Equal(("done", 0, w.Rosa.Id), (meta.GetProperty("state").GetString(), meta.GetProperty("asks").GetInt32(), meta.GetProperty("startedBy").GetInt64()));
            Assert.Equal(("volume", "pool-01"), (meta.GetProperty("branch").GetProperty("state").GetString(), meta.GetProperty("branch").GetProperty("host").GetString()));
            Assert.True(meta.GetProperty("elapsedMs").GetInt64() >= 0);
        }
        var feed = await w.Rosa.Http.GetFromJsonAsync<JsonElement[]>($"/api/channels/{w.Channel}/posts");
        var root = feed!.Single(p => p.GetProperty("id").GetInt64() == thread);
        Assert.Equal(("done", "What finance wants"), (StatusOf(root)!.Value.GetProperty("state").GetString(), StatusOf(root)!.Value.GetProperty("outcome").GetString()));
        var search = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/search?q=finance");
        var o = search.GetProperty("outcomes").GetProperty("items")[0];
        Assert.Equal((thread, true, w.Rosa.Id), (o.GetProperty("threadId").GetInt64(), o.GetProperty("done").GetBoolean(), o.GetProperty("askedBy").GetInt64()));
        Assert.Contains("\u0002finance\u0003", o.GetProperty("title").GetString(), StringComparison.OrdinalIgnoreCase);
        var jo = await w.App.Join(w.Alex, "jo", "Jo");                 // not in the project: finds no outcome
        Assert.Equal(0, (await jo.Http.GetFromJsonAsync<JsonElement>("/api/search?q=finance")).GetProperty("outcomes").GetProperty("total").GetInt32());

        // a new message opens it again; Reopen does the same by hand
        await w.Rosa.Post(w.Channel, "@researcher and what about Sam's rounding point?", thread);
        Assert.NotEqual("done", ThreadStatus(w, thread));
        Assert.Equal("reopened", JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='outcome'")!).RootElement.GetProperty("state").GetString());
    }

    static string? ThreadStatus(TeamAgentWorld w, long thread)
    {
        var t = w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}").Result;
        return StatusOf(t.GetProperty("root"))?.GetProperty("state").GetString();
    }

    [Fact]
    public async Task A_personal_agent_resolves_a_thread_it_is_in_and_it_can_be_reopened()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer read the channel and resolve this")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        Assert.Equal("working", ThreadStatus(w, thread));
        await McpCall.Tool(w.App, reviewer.Token, "cowork_resolve_thread", new { summary = "Read it." }, thread);
        await reviewer.End(thread);
        await Wait.Until(() => ThreadStatus(w, thread) == "done", "done");
        var meta = JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='outcome'")!).RootElement;
        Assert.Equal("Read it.", meta.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, meta.GetProperty("sandbox").ValueKind);
        // Reopen by hand
        (await w.Rosa.Http.PostAsync($"/api/threads/{thread}/reopen", null)).EnsureSuccessStatusCode();
        Assert.Null(ThreadStatus(w, thread));
    }

    [Fact]
    public async Task A_thread_shows_starting_working_waiting_and_done()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var thread = (await w.Rosa.Post(w.Channel, "@researcher run the tests")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        Assert.Equal("starting", ThreadStatus(w, thread));
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using var box = await FakeSandbox.Connect(w.App, create.Spec);
        await box.NextDelivery();
        Assert.Equal("working", ThreadStatus(w, thread));
        await box.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, "r1", "run bun test", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        var t = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}");
        Assert.Equal(("waiting", "Rosa"), (StatusOf(t.GetProperty("root"))!.Value.GetProperty("state").GetString(), StatusOf(t.GetProperty("root"))!.Value.GetProperty("waitingFor").GetString()));
        var ask = w.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE kind='ask'");
        (await w.Rosa.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "allow" })).EnsureSuccessStatusCode();
        Assert.Equal("working", ThreadStatus(w, thread));
        await McpCall.Tool(w.App, create.Spec.ThreadToken, "cowork_resolve_thread", new { summary = "The tests pass." });
        await box.End();
        await Wait.Until(() => ThreadStatus(w, thread) == "done", "done");
    }

    [Fact]
    public async Task A_done_threads_volume_is_deleted_after_the_retention_time_unless_its_branch_has_changes()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        Assert.Equal(HttpStatusCode.Forbidden, (await w.Rosa.Http.PutAsJsonAsync("/api/settings/sandboxes", new { retentionSeconds = 5 })).StatusCode);
        (await w.Alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { retentionSeconds = 5 })).EnsureSuccessStatusCode();
        async Task<CreateSandbox> Done(Person who, string text)
        {
            var thread = (await who.Post(w.Channel, text)).GetProperty("id").GetInt64();
            var create = await w.Pool.Next<CreateSandbox>();
            await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
            await using (var box = await FakeSandbox.Connect(w.App, create.Spec))
            {
                await box.NextDelivery();
                await McpCall.Tool(w.App, create.Spec.ThreadToken, "cowork_resolve_thread", new { summary = "Done: " + text });
                await box.End();
                await Wait.Until(() => ThreadStatus(w, thread) == "done", "done");
            }
            await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 0);
            await w.Pool.Report((await w.Pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
            return create;
        }
        var first = await Done(w.Rosa, "@researcher look at the cart");
        // after the retention time the pool is asked to delete it, looking for changes first
        var delete = await w.Pool.Next<DeleteSandbox>(seconds: 30);
        Assert.Equal((first.Spec.SandboxId, true, "cowork-sandbox-opencode:2.4.1", "main"), (delete.SandboxId, delete.KeepIfChanged, delete.Image, delete.BaseBranch));
        await w.Pool.Report(delete.SandboxId, SandboxStates.Deleted);
        await Wait.Until(() => w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(first.Spec.SandboxId) }) == "deleted", "deleted");
        Assert.Equal("deleted", JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='outcome' AND thread_id=@t", new { t = first.Spec.ThreadId })!).RootElement.GetProperty("branch").GetProperty("state").GetString());
        Assert.False(w.Pool.HasMore);                                       // asked once

        var second = await Done(w.Sam, "@researcher fix the rounding");
        var delete2 = await w.Pool.Next<DeleteSandbox>(seconds: 30);
        await w.Pool.Conn!.InvokeAsync("Report", new SandboxStateReport(delete2.SandboxId, SandboxStates.Kept, "cowork/fix-the-rounding-3 has 1 commit not on main, so its volume is kept"));
        await Wait.Until(() => w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(second.Spec.SandboxId) }) == "kept", "kept");
        var branch = JsonDocument.Parse(w.App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='outcome' AND thread_id=@t", new { t = second.Spec.ThreadId })!).RootElement.GetProperty("branch");
        Assert.Equal(("kept", "cowork/fix-the-rounding-3 has 1 commit not on main, so its volume is kept"), (branch.GetProperty("state").GetString(), branch.GetProperty("reason").GetString()));
        // a reply to the deleted one starts afresh (a new volume), the kept one resumes
        await w.Rosa.Post(w.Channel, "@researcher one more thing", first.Spec.ThreadId);
        Assert.Equal(first.Spec.SandboxId, (await w.Pool.Next<CreateSandbox>()).Spec.SandboxId);
    }
}
