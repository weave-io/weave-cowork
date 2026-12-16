using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Alex (admin) and the project Growth, which Rosa leads and Sam contributes to, with #pricing; Jo is outside it. Alex makes the team
/// agents (the built-in librarian, others) when a test asks for them; nothing is in Growth's library yet.</summary>
public sealed record LibraryWorld(TestApp App, Person Alex, Person Rosa, Person Sam, Person Jo, long Growth, long Pricing) : IDisposable
{
    public static async Task<LibraryWorld> RosaLeadsGrowth()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa"); var sam = await app.Join(alex, "sam", "Sam"); var jo = await app.Join(alex, "jo", "Jo");
        var r = await rosa.Http.PostAsJsonAsync("/api/projects", new { name = "Growth", about = "Pricing, packaging and launches", memberIds = new[] { sam.Id },
            channels = new[] { new { name = "pricing", kind = "text" } } });
        r.EnsureSuccessStatusCode();
        var growth = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        var pricing = app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='pricing'");
        return new LibraryWorld(app, alex, rosa, sam, jo, growth, pricing);
    }

    /// <summary>Alex sets up the built-in librarian, as Settings › Agents' card does: an ordinary team agent marked as the built-in librarian.</summary>
    public Task<HttpResponseMessage> SetUpTheLibrarian(string handle = "librarian") =>
        Alex.Http.PostAsJsonAsync("/api/agents", new { handle, displayName = "Librarian", instructions = "Keep the library.", placement = "pool",
            image = "cowork-sandbox-opencode:2.4.1", model = "claude-haiku-4.5", builtIn = "librarian" });

    public async Task<long> TheLibrarian(string handle = "librarian") => await AgentId(await SetUpTheLibrarian(handle));

    /// <summary>Alex makes a team agent; <paramref name="enabledInGrowth"/> also enables it in Growth.</summary>
    public async Task<long> TeamAgent(string handle, bool enabledInGrowth = true)
    {
        var id = await AgentId(await Alex.Http.PostAsJsonAsync("/api/agents", new { handle, placement = "pool", image = "cowork-sandbox-opencode:2.4.1", model = "claude-haiku-4.5" }));
        if (enabledInGrowth) (await Alex.Http.PutAsJsonAsync($"/api/projects/{Growth}/agents/{id}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return id;
    }

    /// <summary>Rosa's personal agent, enabled in Growth.</summary>
    public async Task<long> PersonalAgent(string handle)
    {
        var runner = await FakeRunner.Enrol(App, Rosa, handle);
        (await Rosa.Http.PutAsJsonAsync($"/api/projects/{Growth}/agents/{runner.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return runner.AgentId;
    }

    public Task<HttpResponseMessage> Change(Person who, object change) => who.Http.PutAsJsonAsync($"/api/projects/{Growth}/library", change);
    public Task<HttpResponseMessage> TurnOn(Person who) => Change(who, new { on = true });

    public async Task<JsonElement> Library(Person who)
    {
        var r = await who.Http.GetAsync($"/api/projects/{Growth}/library");
        r.EnsureSuccessStatusCode();
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<string> Error(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    static async Task<long> AgentId(HttpResponseMessage r)
    {
        r.EnsureSuccessStatusCode();
        return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();
    }

    public void Dispose() => App.Dispose();
}
