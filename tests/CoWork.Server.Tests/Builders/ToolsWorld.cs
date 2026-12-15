using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Server.Tests.Sandboxing;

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

    /// <summary><paramref name="who"/> gives Checkout app the company's Linear account-wide: what names no team (its projects, documents …).</summary>
    public Task<HttpResponseMessage> AddAccountWide(Person who) =>
        who.Http.PostAsJsonAsync($"/api/projects/{W.ProjectId}/tools", new { connectionId = ConnectionId, resource = Resource.AccountWideId });

    /// <summary><paramref name="who"/> turns "Agents may write" on or off for the team with <paramref name="key"/>.</summary>
    public Task<HttpResponseMessage> AgentsMayWrite(Person who, string key, bool on) =>
        who.Http.PutAsJsonAsync($"/api/projects/{W.ProjectId}/tools/{ConnectionId}/{TeamId(key)}/writes", new { writes = on });

    public Task<HttpResponseMessage> RemoveTool(Person who, string key) => who.Http.DeleteAsync($"/api/projects/{W.ProjectId}/tools/{ConnectionId}/{TeamId(key)}");

    /// <summary>The Tools card as <paramref name="who"/> sees it.</summary>
    public async Task<JsonElement> Tools(Person who) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{W.ProjectId}/tools");

    /// <summary>What "Add from Lumen Labs' connections" lists for <paramref name="who"/>.</summary>
    public async Task<JsonElement> Available(Person who) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{W.ProjectId}/tools/available");

    /// <summary>Alex gives Checkout app Linear's Checkout team (read), with "Agents may write" as <paramref name="writes"/> says.</summary>
    public async Task CheckoutTeamInTheProject(bool writes = false)
    {
        (await AddTool(W.Alex, "LUM")).EnsureSuccessStatusCode();
        if (writes) (await AgentsMayWrite(W.Alex, "LUM", true)).EnsureSuccessStatusCode();
    }

    /// <summary><paramref name="who"/> gives the researcher work; its sandbox runs and its turn is open.</summary>
    public Task<ResearcherThread> ThreadStartedBy(Func<TeamAgentWorld, Person> who, string text = "@researcher fix LUM-142") => ResearcherThread.StartedBy(who, text, W);

    /// <summary>The researcher's harness calls a Linear tool through the tool gateway with its thread token (what the pool host adds): the
    /// result's text, and whether it is an error.</summary>
    public async Task<(string Text, bool Error)> CallTool(ResearcherThread t, string tool, object args)
    {
        var res = await App.ClientWith(t.Token).PostAsJsonAsync($"/connections/{ConnectionId}/mcp", new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments = args } });
        res.EnsureSuccessStatusCode();
        var result = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
        return (string.Join("\n", result.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("text").GetString())), result.GetProperty("isError").GetBoolean());
    }

    /// <summary>The ask card the last request opened.</summary>
    public long LastAsk() => Dapper.SqlMapper.ExecuteScalar<long>(App.Sql(), "SELECT MAX(id) FROM posts WHERE kind='ask'");

    public Task<HttpResponseMessage> Answer(Person who, long askId, string? optionId) => who.Http.PostAsJsonAsync($"/api/posts/{askId}/answer", new { optionId });

    public async ValueTask DisposeAsync() { await W.DisposeAsync(); await Linear.DisposeAsync(); }
}
