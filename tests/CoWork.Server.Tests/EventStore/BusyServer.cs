using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// A server that has had a bit of everything happen to it, so that every stream and every projection table has something in it: invites,
/// roles, public, private and voice channels changed and deleted, a personal agent (reviewer) that answered, used a tool and was allowed
/// something, one (sleeper) whose runner never connected so what is said to it waits, a redacted and a deleted post, a person and an agent
/// removed, a project with a folder, grants and a channel moved in and out, a renamed thread, a refused mention, and a pool whose sandbox
/// answered through the model gateway, was suspended, and a second that failed to start. reviewer's runner has disconnected at the end.
/// </summary>
public sealed record BusyServer(TestApp App, Person Alex, Person Rosa, FakeRunner Reviewer, FakeRunner Sleeper) : IAsyncDisposable
{
    public const string ModelProviderKey = "sk-busy-secret-77";

    public static async Task<BusyServer> ABusyServer()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var spare = await app.Invite(alex); (await alex.Http.DeleteAsync($"/api/invites/{spare}")).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/people/{rosa.Id}/role", new { role = "admin" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/people/{rosa.Id}/role", new { role = "member" })).EnsureSuccessStatusCode();

        var checkout = await alex.Channel("checkout-app");
        var leads = await alex.Channel("leads", priv: true);
        await alex.VoiceChannel("standup");
        (await alex.Http.PutAsync($"/api/channels/{leads}/members/{rosa.Id}", null)).EnsureSuccessStatusCode();
        (await alex.Http.DeleteAsync($"/api/channels/{leads}/members/{rosa.Id}")).EnsureSuccessStatusCode();
        (await alex.Http.PatchAsJsonAsync($"/api/channels/{checkout}", new { name = "checkout", topic = "The checkout app" })).EnsureSuccessStatusCode();
        (await alex.Http.PatchAsJsonAsync($"/api/channels/{leads}", new { isPrivate = false })).EnsureSuccessStatusCode();
        var scratch = await alex.Channel("scratch"); await alex.Post(scratch, "this goes away");
        (await alex.Http.DeleteAsync($"/api/channels/{scratch}")).EnsureSuccessStatusCode();

        var reviewer = await FakeRunner.Enrol(app, alex, "reviewer");
        (await alex.Http.PutAsync($"/api/channels/{checkout}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/agents/{reviewer.AgentId}", new { displayName = "Reviewer", about = "Reads code", instructions = "Be brief.", harnessCommand = "opencode acp", workspace = "/work/lumen", recordToolOutput = true })).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var sleeper = await FakeRunner.Enrol(app, alex, "sleeper");                 // enrolled, never connects: what is said to it waits
        (await alex.Http.PutAsync($"/api/channels/{checkout}/members/{sleeper.AgentId}", null)).EnsureSuccessStatusCode();
        (await alex.Http.PostAsync($"/api/agents/{sleeper.AgentId}/code", null)).EnsureSuccessStatusCode();

        var root = (await alex.Post(checkout, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        await reviewer.Say(root, "Let me look.");
        await reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        await reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "t1", "read README.md", null, "completed", 4, "abcd", "text"));
        await reviewer.Say(root, "It's an app."); await reviewer.End(root);
        await rosa.Post(checkout, "@reviewer and the tests?", root);
        await reviewer.NextDelivery();
        await reviewer.Conn!.InvokeAsync("RequestPermission", new PermissionRequestMsg(root, "r1", "run git log -3", new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        var ask = Scalar<long>(app, "SELECT id FROM posts WHERE kind='ask'");
        (await alex.Http.PostAsJsonAsync($"/api/posts/{ask}/answer", new { optionId = "allow" })).EnsureSuccessStatusCode();
        await reviewer.Say(root, "Three commits."); await reviewer.End(root);
        await alex.Post(checkout, "@sleeper are you there?");                       // queued: no runner yet
        var oops = (await alex.Post(checkout, "an api key sk-123 by mistake")).GetProperty("id").GetInt64();
        (await alex.Http.PostAsync($"/api/posts/{oops}/redact", null)).EnsureSuccessStatusCode();
        var typo = (await rosa.Post(checkout, "teh checkout")).GetProperty("id").GetInt64();
        (await rosa.Http.DeleteAsync($"/api/posts/{typo}")).EnsureSuccessStatusCode();

        var bob = await app.Join(alex, "bob", "Bob");
        await using (var bobot = await FakeRunner.Enrol(app, bob, "bobot")) { }
        (await alex.Http.DeleteAsync($"/api/people/{bob.Id}")).EnsureSuccessStatusCode();
        var gone = await FakeRunner.Enrol(app, alex, "gone");
        (await alex.Http.DeleteAsync($"/api/agents/{gone.AgentId}")).EnsureSuccessStatusCode();

        // a project with people, a repository, channels of its own, an agent with its grant, and a channel moved in and out
        var proj = (await (await alex.Http.PostAsJsonAsync("/api/projects", new { name = "Checkout app", about = "Cart and payment", memberIds = new[] { rosa.Id },
            workspace = new { kind = "repository", url = "/srv/git/checkout-app.git", branch = "main" }, channels = new[] { new { name = "checkout-proj", kind = "text" }, new { name = "checkout-standup", kind = "voice" } } }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await alex.Http.PostAsJsonAsync($"/api/projects/{proj}/workspaces", new { name = "specs", kind = "folder", path = "/srv/specs", host = "build-02" })).EnsureSuccessStatusCode();
        (await alex.Http.PatchAsJsonAsync($"/api/projects/{proj}", new { about = "Cart, payment and order confirmation" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{proj}/agents/{reviewer.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{proj}/agents/{reviewer.AgentId}", new { takesWorkFrom = "owner" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{proj}/members/{rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/channels/{leads}/project", new { projectId = proj })).EnsureSuccessStatusCode();
        (await alex.Http.PutAsJsonAsync($"/api/channels/{leads}/project", new { projectId = (long?)null })).EnsureSuccessStatusCode();
        var projCh = Scalar<long>(app, "SELECT id FROM channels WHERE name='checkout-proj'");
        await rosa.Post(projCh, "@reviewer can you look at the cart?");          // owner only: a short reply, no turn

        // a thread renamed by someone who wrote in it, a mention that can't reach its agent (a short reply in a new thread), a thread read
        (await rosa.Http.PutAsJsonAsync($"/api/threads/{root}/title", new { title = "What the repository does" })).EnsureSuccessStatusCode();
        await rosa.Post(leads, "@reviewer are you in here?");
        (await rosa.Http.PostAsync($"/api/threads/{root}/read", null)).EnsureSuccessStatusCode();

        // a pool with one slot, a team agent in the project, a sandbox that answers through the gateway and is suspended, a second
        // thread that waited for the slot and failed to start
        await using (var up = await FakeUpstream.Start())
        await using (var pool = await FakePool.Enrol(app, alex, slots: 1))
        {
            (await alex.Http.PutAsJsonAsync("/api/settings/models", new { kind = "openai-compatible", baseUrl = up.BaseUrl, apiKey = ModelProviderKey })).EnsureSuccessStatusCode();
            (await alex.Http.PutAsJsonAsync("/api/settings/sandboxes", new { idleSeconds = 3600 })).EnsureSuccessStatusCode();
            var researcher = (await (await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "researcher", harnessCommand = "opencode acp", placement = "pool", model = "claude-haiku-4.5" }))
                .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();
            (await alex.Http.PutAsJsonAsync($"/api/projects/{proj}/agents/{researcher}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
            await rosa.Post(projCh, "@researcher compare three tax APIs");
            await alex.Post(projCh, "@researcher and how they refund");              // one slot: this one waits
            var create = await pool.Next<CreateSandbox>();
            await pool.Report(create.Spec.SandboxId, SandboxStates.Running);
            await using (var box = await FakeSandbox.Connect(app, create.Spec))
            {
                await box.NextDelivery();
                var gw = app.CreateClient(); gw.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", create.Spec.ThreadToken);
                (await gw.PostAsJsonAsync("/gateway/v1/chat/completions", new { model = "claude-haiku-4.5", stream = true, messages = new[] { new { role = "user", content = "hi" } } })).EnsureSuccessStatusCode();
                await Wait.Until(() => Count(app, "type='ModelUsageRecorded'") > 0, "the model usage to be recorded");
                await box.Say("Tallyrate fits best."); await box.End();
                await Wait.Until(() => Count(app, "type='TurnEnded' AND actor_id=@researcher", new { researcher }) > 0, "researcher's turn to end");
            }
            await app.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(create.Spec.SandboxId)!.Value, "idle", 3600);
            await pool.Report((await pool.Next<SuspendSandbox>()).SandboxId, SandboxStates.Suspended);
            var waited = await pool.Next<CreateSandbox>();                           // the one that waited gets the slot
            await pool.Report(waited.Spec.SandboxId, SandboxStates.Failed, "no such image");
            await Wait.Until(() => Count(app, "type='SandboxFailed'") > 0, "the sandbox to fail");
        }
        await Wait.Until(() => Count(app, "type='PoolDisconnected'") > 0, "the pool to disconnect");

        await reviewer.Conn!.StopAsync();
        await Wait.Until(() => Count(app, "type='RunnerDisconnected'") > 0, "the server to notice reviewer's runner went");
        return new BusyServer(app, alex, rosa, reviewer, sleeper);
    }

    static T Scalar<T>(TestApp app, string sql, object? args = null) { using var c = app.Sql(); return c.ExecuteScalar<T>(sql, args)!; }
    static int Count(TestApp app, string where, object? args = null) => Scalar<int>(app, "SELECT COUNT(*) FROM events WHERE " + where, args);

    public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); await Sleeper.DisposeAsync(); App.Dispose(); }
}
