using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Server.Tests.Sandboxing;

namespace CoWork.Server.Tests;

/// <summary>
/// The researcher team agent in Checkout app (<see cref="TeamAgentWorld"/>) on a server whose admin, Alex, installed the Google Docs package
/// over a pretend Google (<see cref="FakeGoogle"/>: shared drives Checkout and Finance) and connected CoWork's account. Steps for the project's
/// shared drives and for calling Google's tools through the tool gateway as the researcher's harness.
/// </summary>
public sealed record GoogleWorld(TeamAgentWorld W, FakeGoogle Google, long ConnectionId) : IAsyncDisposable
{
    public TestApp App => W.App;

    public static async Task<GoogleWorld> ResearcherWithLumenLabsOnGoogle(bool shareAToolName = false)
    {
        var google = await FakeGoogle.Start();
        google.ShareAToolName = shareAToolName;
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp());
        return new GoogleWorld(w, google, await GooglePackage.Connected(w.App, w.Alex, google.Url));
    }

    /// <summary>Alex gives Checkout app a resource of the company's Google Docs, by id: a shared drive, or account-wide.</summary>
    public async Task InTheProject(string resource) =>
        (await W.Alex.Http.PostAsJsonAsync($"/api/projects/{W.ProjectId}/tools", new { connectionId = ConnectionId, resource })).EnsureSuccessStatusCode();

    public Task<ResearcherThread> ThreadStartedBy(Func<TeamAgentWorld, Person> who, string text = "@researcher fix the refund rules") => ResearcherThread.StartedBy(who, text, W);

    public async Task<JsonElement> Mcp(ResearcherThread t, string method, object? @params = null)
    {
        var res = await App.ClientWith(t.Token).PostAsJsonAsync($"/connections/{ConnectionId}/mcp", new { jsonrpc = "2.0", id = 1, method, @params = @params ?? new { } });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("result");
    }

    public async Task<(string Text, bool Error)> CallTool(ResearcherThread t, string tool, object args)
    {
        var result = await Mcp(t, "tools/call", new { name = tool, arguments = args });
        return (string.Join("\n", result.GetProperty("content").EnumerateArray().Select(c => c.GetProperty("text").GetString())), result.GetProperty("isError").GetBoolean());
    }

    public async ValueTask DisposeAsync() { await W.DisposeAsync(); await Google.DisposeAsync(); }
}
