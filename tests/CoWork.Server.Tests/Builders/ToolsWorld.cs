using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests;

/// <summary>
/// The researcher team agent in Checkout app (<see cref="TeamAgentWorld"/>) on a server whose admin, Alex, connected the Lumen Labs workspace
/// on a pretend Linear (<see cref="FakeLinear"/>: the teams Checkout LUM, Payments PAY, Growth GRO). Alex is a lead of Checkout app; Rosa and
/// Sam are contributors. Steps for the project's Tools card, by team key.
/// </summary>
public sealed record ToolsWorld(TeamAgentWorld W, FakeLinear Linear, long ConnectionId) : IAsyncDisposable
{
    public TestApp App => W.App;

    public static async Task<ToolsWorld> ResearcherWithLumenLabsOnLinear()
    {
        var linear = await FakeLinear.Start();
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(settings: linear.Settings));
        var connection = await LinearWorld.LumenLabsOnLinear(w.App, linear, w.Alex);
        return new ToolsWorld(w, linear, connection);
    }

    public static string TeamId(string key) => FakeLinear.Teams.First(t => t.Key == key).Id;

    /// <summary><paramref name="who"/> adds the team with <paramref name="key"/> from the company's Linear to Checkout app's tools.</summary>
    public Task<HttpResponseMessage> AddTool(Person who, string key) =>
        who.Http.PostAsJsonAsync($"/api/projects/{W.ProjectId}/tools", new { connectionId = ConnectionId, resource = TeamId(key) });

    /// <summary><paramref name="who"/> turns "Agents may write" on or off for the team with <paramref name="key"/>.</summary>
    public Task<HttpResponseMessage> AgentsMayWrite(Person who, string key, bool on) =>
        who.Http.PutAsJsonAsync($"/api/projects/{W.ProjectId}/tools/{ConnectionId}/{TeamId(key)}/writes", new { writes = on });

    public Task<HttpResponseMessage> RemoveTool(Person who, string key) => who.Http.DeleteAsync($"/api/projects/{W.ProjectId}/tools/{ConnectionId}/{TeamId(key)}");

    /// <summary>The Tools card as <paramref name="who"/> sees it.</summary>
    public async Task<JsonElement> Tools(Person who) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{W.ProjectId}/tools");

    /// <summary>What "Add from Lumen Labs' connections" lists for <paramref name="who"/>.</summary>
    public async Task<JsonElement> Available(Person who) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{W.ProjectId}/tools/available");

    public async ValueTask DisposeAsync() { await W.DisposeAsync(); await Linear.DisposeAsync(); }
}
