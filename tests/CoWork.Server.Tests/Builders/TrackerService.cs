using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests;

/// <summary>
/// A canvas package with a service, for the canvas protocol's tests: Lumen Labs' Tracker shows one issue on their tracker. Its kind is drawn
/// by its service (<c>"view": { "frame": …, "service": true }</c>); its actions are <c>close</c>, which asks whoever answers for the agent,
/// and <c>comment</c>, which doesn't.
/// </summary>
public static class TrackerPackage
{
    public const string Id = "tracker";

    public static string Manifest(string version = "0.1.0") => $$"""
        {
          "id": "tracker", "version": "{{version}}", "engines": { "cowork-canvas": "^1" },
          "title": "Issue", "publisher": "Lumen Labs", "summary": "An issue on the tracker; closing it asks first",
          "description": "An issue on Lumen Labs' tracker. Open one with { number }. Act to close it or comment on it.",
          "input": { "type": "object", "properties": { "number": { "type": "integer" } }, "required": ["number"] },
          "key": "/number",
          "state": { "schema": { "type": "object", "properties": { "title": { "type": "string" }, "status": { "type": "string" }, "comments": { "type": "integer" } } }, "initial": {} },
          "view": { "frame": "./index.html", "service": true },
          "actions": [
            { "name": "close", "description": "Close the issue.", "asks": true },
            { "name": "comment", "description": "Comment on the issue.", "input": { "type": "object", "properties": { "text": { "type": "string" } }, "required": ["text"] } }
          ]
        }
        """;

    public static byte[] Zip(string version = "0.1.0") => CanvasPackageZip.Zip(new Dictionary<string, string>
    {
        ["canvas.json"] = Manifest(version),
        ["index.html"] = "<!doctype html><html><head></head><body><main id=\"issue\"></main></body></html>",
    });

    /// <summary>An admin installs it: the answer has its service's one-time code.</summary>
    public static async Task<string> Install(Person admin, string version = "0.1.0")
    {
        var res = await CanvasPackageZip.Install(admin, Zip(version));
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("service").GetProperty("code").GetString()!;
    }
}

/// <summary>A pretend canvas service for the Tracker: enrols with a code, connects to /hubs/canvas, declares its canvas.json, answers Open
/// with the issue's state, and records the actions and closes it's sent. <see cref="Answer"/> decides how it carries out an action.</summary>
public sealed class FakeTrackerService : IAsyncDisposable
{
    public string Token = "";
    public HubConnection? Conn;
    public readonly Channel<CanvasServiceAct> Acts = Channel.CreateUnbounded<CanvasServiceAct>();
    public readonly Channel<CanvasServiceClose> Closes = Channel.CreateUnbounded<CanvasServiceClose>();
    public readonly Channel<CanvasServiceOpen> Opens = Channel.CreateUnbounded<CanvasServiceOpen>();
    /// <summary>What it answers Open with: the issue's state.</summary>
    public Func<CanvasServiceOpen, JsonNode?> State = o => new JsonObject { ["title"] = $"Refunds round per line (#{o.Input.GetProperty("number")})", ["status"] = "open", ["comments"] = 2 };
    /// <summary>When true, it carries out each action at once: closing pushes the closed state (again, against the version it's told, if its
    /// push was stale), and it answers with the outcome.</summary>
    public bool Answer = true;
    /// <summary>When set, it answers Open only once this completes: its answer is slow to reach CoWork.</summary>
    public TaskCompletionSource? HoldOpen;
    /// <summary>When set, it starts carrying out an action only once this completes: it was sent the action, and is slow to act on it.</summary>
    public TaskCompletionSource? HoldActing;
    private readonly TestApp _app;
    private FakeTrackerService(TestApp app) { _app = app; }

    public static async Task<FakeTrackerService> Enrol(TestApp app, string code, bool connect = true, string? manifest = null, int protocol = CanvasProtocol.Version)
    {
        var e = await app.CreateClient().PostAsJsonAsync(CanvasProtocol.EnrolRoute, new CanvasServiceEnrolRequest(code, "tracker-box"));
        e.EnsureSuccessStatusCode();
        var s = new FakeTrackerService(app) { Token = (await e.Content.ReadFromJsonAsync<CanvasServiceEnrolResponse>())!.Token };
        if (connect) Assert.True((await s.Connect(manifest, protocol)).Ok);
        return s;
    }

    /// <summary>Connects and declares (its own canvas.json, unless told otherwise); returns what the server answered.</summary>
    public async Task<CanvasServiceDeclared> Connect(string? manifest = null, int protocol = CanvasProtocol.Version)
    {
        Conn = FakePool.HubFor(_app, CanvasProtocol.Hub, Token);
        return await Declare(manifest, protocol);
    }

    /// <summary>Connects over a WebSocket, as a real service does, and declares.</summary>
    public async Task<CanvasServiceDeclared> ConnectOverWebSockets()
    {
        Conn = new HubConnectionBuilder().WithUrl(new Uri(_app.Server.BaseAddress, CanvasProtocol.Hub), o =>
        {
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.WebSockets;
            o.SkipNegotiation = true;
            o.WebSocketFactory = async (context, ct) =>
            {
                var ws = _app.Server.CreateWebSocketClient();
                ws.ConfigureRequest = r => r.Headers["Authorization"] = "Bearer " + Token;
                return _socket = await ws.ConnectAsync(context.Uri, ct);
            };
        }).Build();
        return await Declare(null, CanvasProtocol.Version);
    }

    /// <summary>Its network goes away: the socket is cut without closing it, as when its machine loses its connection.</summary>
    public void LoseTheNetwork() => _socket!.Abort();
    private System.Net.WebSockets.WebSocket? _socket;

    async Task<CanvasServiceDeclared> Declare(string? manifest, int protocol)
    {
        var conn = Conn!;
        conn.On<CanvasServiceOpen, CanvasServiceState>(CanvasProtocol.Open, async o =>
        {
            Opens.Writer.TryWrite(o);
            if (HoldOpen is { } held) await held.Task;
            return State(o) is { } state ? new CanvasServiceState(JsonDocument.Parse(state.ToJsonString()).RootElement.Clone()) : new CanvasServiceState(null, "There's no such issue.");
        });
        conn.On<CanvasServiceAct>(CanvasProtocol.Act, a =>
        {
            Acts.Writer.TryWrite(a);
            if (Answer) _ = Task.Run(() => CarryOut(a));
        });
        conn.On<CanvasServiceClose>(CanvasProtocol.Close, c => Closes.Writer.TryWrite(c));
        await conn.StartAsync();
        try { return await conn.InvokeAsync<CanvasServiceDeclared>(CanvasProtocol.Declare, new CanvasServiceDeclare(protocol, JsonDocument.Parse(manifest ?? TrackerPackage.Manifest()).RootElement.Clone())); }
        catch (Exception e) when (e is not Xunit.Sdk.XunitException) { return new CanvasServiceDeclared(false, e.Message, 0, []); }
    }

    async Task CarryOut(CanvasServiceAct a)
    {
        if (HoldActing is { } held) await held.Task;
        if (a.Action == "close")
        {
            // against the version the action was sent with; a stale push is made again against the version CoWork has now (the Forge's README)
            var pushed = await Push(a.CanvasId, [new JsonObject { ["op"] = "replace", ["path"] = "/status", ["value"] = "closed" }], a.Canvas.GetProperty("version").GetInt32());
            for (var attempt = 0; attempt < 3 && pushed.Stale; attempt++)
                pushed = await Push(a.CanvasId, [new JsonObject { ["op"] = "replace", ["path"] = "/status", ["value"] = "closed" }], pushed.Version);
        }
        await Outcome(a, true, a.Action == "close" ? "Closed the issue." : "Commented.");
    }

    public Task<CanvasServicePushed> Push(long canvas, JsonArray patch, int ifVersion) =>
        Conn!.InvokeAsync<CanvasServicePushed>(CanvasProtocol.PushState, new CanvasServicePush(canvas, JsonDocument.Parse(patch.ToJsonString()).RootElement.Clone(), ifVersion));

    public Task<bool> Outcome(CanvasServiceAct a, bool ok, string text) =>
        Conn!.InvokeAsync<bool>(CanvasProtocol.Outcome, new CanvasServiceOutcome(a.CanvasId, a.RequestId, ok, text));

    public static async Task<T> Next<T>(Channel<T> ch, int seconds = 15)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        return await ch.Reader.ReadAsync(cts.Token);
    }

    /// <summary>Its process stops: the connection closes, and it returns once the server knows.</summary>
    public async Task Stop()
    {
        await Conn!.DisposeAsync();
        var services = _app.Services.GetService(typeof(CanvasServices)) as CanvasServices;
        await Wait.Until(() => !services!.IsOnline(TrackerPackage.Id), "the tracker's service to drop");
    }

    public async ValueTask DisposeAsync() { if (Conn is not null) await Conn.DisposeAsync(); }
}

/// <summary>The researcher's world with the Tracker installed by Alex and turned on in Checkout app, its service connected, and Rosa's thread in
/// which the researcher opened issue 7 (canvas 1). Rosa answers for the researcher there.</summary>
public sealed record TrackerThread(ResearcherThread T, FakeTrackerService Service) : IAsyncDisposable
{
    public const long Issue = 1;
    public TestApp App => T.W.App;

    /// <param name="holdOpen">When given, the service answers Open only once it completes.</param>
    public static async Task<TrackerThread> Opened(bool serviceConnected = true, IReadOnlyDictionary<string, string>? settings = null, TaskCompletionSource? holdOpen = null)
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(existing: new TestApp(settings: settings));
        var code = await TrackerPackage.Install(w.Alex);
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/canvas-packages/{TrackerPackage.Id}", new { enabled = true })).EnsureSuccessStatusCode();
        var service = await FakeTrackerService.Enrol(w.App, code, serviceConnected);
        service.HoldOpen = holdOpen;
        var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher close issue 7 once the refunds fix is out", w);
        var (text, error) = await McpCall.Tool(w.App, t.Token, "cowork_canvas_open", new { kind = TrackerPackage.Id, input = new { number = 7 }, title = "Issue 7" });
        Assert.False(error, text);
        return new TrackerThread(t, service);
    }

    public Task<(string Text, bool Error)> Act(string action, object? input = null) =>
        McpCall.Tool(App, T.Token, "cowork_canvas_act", new { canvasId = Issue, action, input = input ?? new { } });

    public int Version => App.Sql().ExecuteScalar<int>("SELECT version FROM canvases WHERE id=@Issue", new { Issue });
    public JsonNode? State => JsonNode.Parse(App.Sql().ExecuteScalar<string>("SELECT state FROM canvases WHERE id=@Issue", new { Issue }) ?? "null");

    public async ValueTask DisposeAsync() { await Service.DisposeAsync(); await T.DisposeAsync(); }
}
