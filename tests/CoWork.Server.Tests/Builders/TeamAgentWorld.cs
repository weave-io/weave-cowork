using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Alex (admin) connects a pool, makes the researcher team agent and enables it in the project "Checkout app" (a repository) with
/// Rosa and Sam; the project's channel is #checkout-app. A fake pool and a fake runner inside the sandbox stand in for podman and the harness.</summary>
public sealed record TeamAgentWorld(TestApp App, Person Alex, Person Rosa, Person Sam, FakePool Pool, long ResearcherId, long ProjectId, long Channel) : IAsyncDisposable
{
    /// <param name="slots">How many sandboxes the pool runs at once.</param>
    /// <param name="existing">A server already made (e.g. one with voice or on an older database) instead of a new one.</param>
    public static async Task<TeamAgentWorld> ResearcherInCheckoutApp(int slots = 2, TestApp? existing = null)
    {
        var app = existing ?? new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam");
        var pool = await FakePool.Enrol(app, alex, slots);
        var t = await alex.Http.PostAsJsonAsync("/api/agents", new { handle = "researcher", about = "Reads code and the web", instructions = "Be brief.", harnessCommand = "opencode acp",
            placement = "pool", image = "cowork-sandbox-opencode:2.4.1", model = "claude-haiku-4.5" });
        t.EnsureSuccessStatusCode();
        var researcher = (await t.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();
        var p = await alex.Http.PostAsJsonAsync("/api/projects", new { name = "Checkout app", about = "Cart and payment", memberIds = new[] { rosa.Id, sam.Id },
            folder = new { kind = "repository", name = "app", url = "/srv/git/checkout-app.git", branch = "main" }, channels = new[] { new { name = "checkout-app", kind = "text" } } });
        p.EnsureSuccessStatusCode();
        var project = (await p.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{researcher}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        var channel = app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='checkout-app'");
        return new TeamAgentWorld(app, alex, rosa, sam, pool, researcher, project, channel);
    }

    /// <summary><paramref name="who"/> posts in #checkout-app (a mention of the researcher starts a thread) and the pool is asked to create its sandbox.</summary>
    public async Task<(long Thread, CreateSandbox Create)> Ask(Person who, string text)
    {
        var thread = (await who.Post(Channel, text)).GetProperty("id").GetInt64();
        var create = await Pool.Next<CreateSandbox>();
        Assert.Equal(thread, create.Spec.ThreadId);
        return (thread, create);
    }

    /// <summary>The pool reports the sandbox running and the runner inside it connects with its thread token, saying <paramref name="version"/>
    /// (none: a runner from before versions).</summary>
    public async Task<FakeSandbox> Start(SandboxSpec spec, RunnerVersion? version = null)
    {
        await Pool.Report(spec.SandboxId, SandboxStates.Running);
        return await FakeSandbox.Connect(App, spec, version);
    }

    /// <summary>The meta of a post: the starting card's steps, a thread's status, an ask's options.</summary>
    public JsonElement Card(long postId) => JsonDocument.Parse(App.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE id=@postId", new { postId })!).RootElement;
    public static string Step(JsonElement card, string key) => card.GetProperty("steps").EnumerateArray().First(s => s.GetProperty("key").GetString() == key).GetProperty("text").GetString()!;
    public static string StepState(JsonElement card, string key) => card.GetProperty("steps").EnumerateArray().First(s => s.GetProperty("key").GetString() == key).GetProperty("state").GetString()!;

    public async ValueTask DisposeAsync() { await Pool.DisposeAsync(); App.Dispose(); }
}
