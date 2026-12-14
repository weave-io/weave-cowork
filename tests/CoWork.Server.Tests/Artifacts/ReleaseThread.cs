using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>
/// A built-in canvas kind that exists only in these tests, to prove actions before any canvas service does: a release, opened with its
/// version. <c>check</c> runs its checks (no ask), <c>ship</c> ships it (it asks whoever answers for the agent first), <c>hold</c> holds until
/// the test lets it go, and <c>yank</c> fails as the kind refuses it. It remembers every action it ran.
/// </summary>
public sealed class ReleaseCanvas : ICanvasKind
{
    public const string Id = "release";
    public readonly ConcurrentQueue<CanvasAct> Ran = new();
    public readonly TaskCompletionSource Released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public CanvasKindDeclaration Declaration { get; } = new(Id, "Release", "A release of the checkout app, by its version.", CanvasKindDeclaration.BuiltIn,
        new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["version"] = new JsonObject { ["type"] = "string" } }, ["required"] = new JsonArray("version") },
        null,
        [
            new CanvasActionDeclaration("check", "Run the release's checks.", new JsonObject { ["type"] = "object" }, Asks: false),
            new CanvasActionDeclaration("ship", "Ship the release to everyone.", new JsonObject
            {
                ["type"] = "object", ["properties"] = new JsonObject { ["percent"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 100 } },
                ["additionalProperties"] = false,
            }, Asks: true),
            new CanvasActionDeclaration("hold", "Hold the release train.", new JsonObject { ["type"] = "object" }, Asks: false),
            new CanvasActionDeclaration("yank", "Yank the release.", new JsonObject { ["type"] = "object" }, Asks: false),
        ], [], Key: "/version");

    public CanvasCheck CheckInput(JsonNode? input) => input?["version"] is JsonValue ? CanvasCheck.Fine : CanvasCheck.Refused("a release opens with its version");
    public CanvasCheck CheckState(JsonNode? state) => CanvasCheck.Fine;
    public string Read(CanvasReading canvas) => $"release {canvas.Input?["version"]}";

    public async Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default)
    {
        Ran.Enqueue(act);
        switch (act.Action)
        {
            case "check": return new(true, "3 checks passed.");
            case "ship": return new(true, $"Shipped {act.Input?["percent"] ?? 100}% of checkout.");
            case "hold": await Released.Task.WaitAsync(ct); return new(true, "Held, then let go.");
            default: return new(false, "A release that shipped can't be yanked.");
        }
    }
}

/// <summary>Rosa's thread with the researcher team agent (Rosa answers for it there), on a server that has the Release kind, in which the
/// researcher opened release 1.2.0 (canvas 1).</summary>
public sealed record ReleaseThread(ResearcherThread T, ReleaseCanvas Kind) : IAsyncDisposable
{
    public const long Release = 1;
    public TestApp App => T.W.App;

    public static async Task<ReleaseThread> Opened(IReadOnlyDictionary<string, string>? settings = null)
    {
        var kind = new ReleaseCanvas();
        var app = new TestApp(settings: settings, services: s => s.AddSingleton<ICanvasKind>(kind));
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: app);
        var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher ship checkout 1.2.0", w);
        var (text, error) = await McpCall.Tool(app, t.Token, "cowork_canvas_open", new { kind = ReleaseCanvas.Id, input = new { version = "1.2.0" } });
        Assert.False(error, text);
        return new ReleaseThread(t, kind);
    }

    /// <summary>The researcher calls cowork_canvas_act on the release.</summary>
    public Task<(string Text, bool Error)> Act(string action, object? input = null, long canvas = Release) =>
        McpCall.Tool(App, T.Token, "cowork_canvas_act", new { canvasId = canvas, action, input = input ?? new { } });

    /// <summary>The ask the action raised in the thread (its post), once there is one.</summary>
    public async Task<long> AskPost() =>
        (long)await Wait.For<object>(() => App.Sql().ExecuteScalar<long?>("SELECT ask_post_id FROM canvas_actions WHERE ask_post_id IS NOT NULL ORDER BY id DESC LIMIT 1"), "the ask");

    public Task<HttpResponseMessage> Answer(Person who, long post, string option) => who.Http.PostAsJsonAsync($"/api/posts/{post}/answer", new { optionId = option });

    public JsonElement AskCard(long post) => T.W.Card(post);

    public string StateOf(long action) => App.Sql().ExecuteScalar<string>("SELECT state FROM canvas_actions WHERE id=@action", new { action })!;

    public int Count(string type) => App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type=@type", new { type });

    public async ValueTask DisposeAsync() { Kind.Released.TrySetResult(); await T.DisposeAsync(); }
}
