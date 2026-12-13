using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>
/// The researcher team agent in Checkout app (<see cref="TeamAgentWorld"/>) on a server whose admin, Alex, connected lumen-labs on a pretend
/// GitHub (<see cref="FakeGitHub"/>: checkout-app, payments-api, design-notes). Checkout app's repository is lumen-labs/checkout-app on GitHub,
/// so that one is its standing access; the others the company's connection reaches, and a task asks for. Alex is a lead of Checkout app;
/// Rosa and Sam are contributors.
/// </summary>
public sealed record AccessWorld(TeamAgentWorld W, FakeGitHub GitHub, long ConnectionId) : IAsyncDisposable
{
    public TestApp App => W.App;

    public static async Task<AccessWorld> ResearcherWithLumenLabsOnGitHub()
    {
        var gh = await FakeGitHub.Start();
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(settings: gh.Settings));
        var connection = await ConnectionsWorld.LumenLabsOnGitHub(w.App, gh, w.Alex);
        (await w.Alex.Http.PostAsJsonAsync($"/api/projects/{w.ProjectId}/folders",
            new { kind = "repository", name = "checkout-app", url = "https://github.com/lumen-labs/checkout-app.git", branch = "main" })).EnsureSuccessStatusCode();
        return new AccessWorld(w, gh, connection);
    }

    /// <summary><paramref name="who"/> gives the researcher work; its sandbox runs and its turn is open.</summary>
    public Task<ResearcherThread> ThreadStartedBy(Func<TeamAgentWorld, Person> who, string text = "@researcher fix the refund rounding") =>
        ResearcherThread.StartedBy(who, text, W);

    /// <summary>The researcher calls cowork_request_access in its thread.</summary>
    public Task<(string Text, bool Error)> RequestAccess(ResearcherThread t, string resource, string level = "write", string why = "The fix is in this repository.") =>
        McpCall.Tool(App, t.Token, "cowork_request_access", new { resource, level, why });

    /// <summary>The ask card the last request opened.</summary>
    public long LastAsk() => App.Sql().ExecuteScalar<long>("SELECT MAX(id) FROM posts WHERE kind='ask'");

    public Task<HttpResponseMessage> Answer(Person who, long askId, string? optionId) => who.Http.PostAsJsonAsync($"/api/posts/{askId}/answer", new { optionId });

    /// <summary>The latest event of <paramref name="type"/> about access, once it is recorded.</summary>
    public async Task<StoredEvent> Recorded(string type)
    {
        await App.UntilRecorded(type);
        return App.Events(type)[^1];
    }

    public JsonElement Card(long postId) => W.Card(postId);

    public async ValueTask DisposeAsync() { await W.DisposeAsync(); await GitHub.DisposeAsync(); }
}
