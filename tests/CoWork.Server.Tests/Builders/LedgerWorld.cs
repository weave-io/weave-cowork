using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Server.Tests.Sandboxing;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>
/// The researcher team agent in Checkout app (<see cref="TeamAgentWorld"/>) on a server whose admin, Alex, installed Ledger's package, started
/// its service (<see cref="FakeLedgerService"/>: books EU and US) and connected Ledger. Alex is a lead of Checkout app; Rosa and Sam are
/// contributors. Steps for the project's tools, by book, and for calling Ledger's tools through the tool gateway as the researcher's harness.
/// </summary>
public sealed record LedgerWorld(TeamAgentWorld W, FakeLedgerService Service, long ConnectionId) : IAsyncDisposable
{
    public TestApp App => W.App;

    public static async Task<LedgerWorld> ResearcherWithLumenLabsOnLedger()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp());
        var service = await FakeLedgerService.Enrol(w.App, await LedgerPackage.Install(w.Alex));
        var authorize = await w.Alex.Http.GetAsync("/api/connections/ledger/authorize");
        await w.Alex.Http.GetAsync(authorize.Headers.Location!.PathAndQuery);
        var connection = w.App.Sql().ExecuteScalar<long>("SELECT id FROM connections WHERE kind='ledger' AND removed_at IS NULL");
        return new LedgerWorld(w, service, connection);
    }

    /// <summary>Alex gives Checkout app Ledger's EU book (read), with "Agents may write" as <paramref name="writes"/> says.</summary>
    public async Task EuBookInTheProject(bool writes = false)
    {
        (await W.Alex.Http.PostAsJsonAsync($"/api/projects/{W.ProjectId}/tools", new { connectionId = ConnectionId, resource = "eu" })).EnsureSuccessStatusCode();
        if (writes) (await W.Alex.Http.PutAsJsonAsync($"/api/projects/{W.ProjectId}/tools/{ConnectionId}/eu/writes", new { writes = true })).EnsureSuccessStatusCode();
    }

    public Task<ResearcherThread> ThreadStartedBy(Func<TeamAgentWorld, Person> who, string text = "@researcher credit Kestrel Coffee") => ResearcherThread.StartedBy(who, text, W);

    /// <summary>The researcher's harness sends <paramref name="method"/> to Ledger's tool gateway with its thread token: the result.</summary>
    public async Task<JsonElement> Mcp(ResearcherThread t, string method, object? @params = null)
    {
        var res = await App.ClientWith(t.Token).PostAsJsonAsync($"/connections/{ConnectionId}/mcp", new { jsonrpc = "2.0", id = 1, method, @params = @params ?? new { } });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
    }

    /// <summary>The researcher's harness calls one of Ledger's tools: the result's text, and whether it is an error.</summary>
    public async Task<(string Text, bool Error)> CallTool(ResearcherThread t, string tool, object args)
    {
        var result = await Mcp(t, "tools/call", new { name = tool, arguments = args });
        return (string.Join("\n", result.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("text").GetString())), result.GetProperty("isError").GetBoolean());
    }

    public async ValueTask DisposeAsync() { await Service.DisposeAsync(); await W.DisposeAsync(); }
}
