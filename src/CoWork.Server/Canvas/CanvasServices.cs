using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// A service kind: a canvas package's own process (its canvas service) gives the state the package's frame draws and carries out its actions,
/// over the canvas protocol (<see cref="CanvasProtocol"/>). CoWork checks what it's given against the kind's schemas, as for a frame kind; only
/// the service changes its state (Change canvas state, as the service), and its actions go to the service (<see cref="CanvasServices.Act"/>),
/// not through <see cref="Act"/>.
/// </summary>
public sealed class ServiceCanvas(CanvasKindDeclaration declaration) : ICanvasKind
{
    public CanvasKindDeclaration Declaration { get; } = declaration;
    public string PackageId => Declaration.Package!.Id;

    public CanvasCheck CheckInput(JsonNode? input) =>
        CanvasSchema.Check(Declaration.InputSchema, input) is { } why ? CanvasCheck.Refused($"That isn't what a {Declaration.Label.ToLowerInvariant()} opens with: {why}.") : CanvasCheck.Fine;

    public CanvasCheck CheckState(JsonNode? state) =>
        CanvasSchema.Check(Declaration.StateSchema, state) is { } why ? CanvasCheck.Refused($"That isn't a state a {Declaration.Label.ToLowerInvariant()} can have: {why}.") : CanvasCheck.Fine;

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"{Declaration.Service} carries out a {Declaration.Label.ToLowerInvariant()}'s actions."));

    public string Read(CanvasReading canvas) =>
        $"title: {canvas.Title}\ninput: {canvas.Input?.ToJsonString() ?? "{}"}\nstate (from {Declaration.Service}): {canvas.State?.ToJsonString() ?? "null"}";
}

/// <summary>One canvas service as the Canvas services view has it.</summary>
public sealed class CanvasServiceRow
{
    public string PackageId { get; set; } = ""; public string Name { get; set; } = ""; public string? Host { get; set; }
    public long? CodeExpires { get; set; } public long? EnrolledAt { get; set; } public long? ConnectedAt { get; set; } public long? LastSeen { get; set; }
    public long? OfflineSince { get; set; } public string? Version { get; set; } public int? Protocol { get; set; } public int Removed { get; set; }

    /// <summary>How people see it: it hasn't connected yet, it's online, or it's offline (gone longer than the grace period).</summary>
    public string Status => OfflineSince is not null ? "offline" : ConnectedAt is null ? "waiting" : "online";
}

/// <summary>
/// The canvas services: which are connected (in memory, like the pools), the Canvas services view (<c>canvas_services</c>, from
/// canvas-service-{package}), and CoWork's side of the canvas protocol to them. It sends Open for a canvas of a service kind when it opens and,
/// for every open one, each time its service connects (what the service answers becomes Change canvas state, as the service); Act for a started
/// action (<see cref="RunAction"/>); Close when a canvas closes. An action started on a service that drops before it answers fails: nothing
/// says whether it happened, so the agent reads the canvas.
/// </summary>
public sealed class CanvasServices : IDisposable
{
    /// <summary>How long a canvas service may be gone before it's offline, as for a pool (COWORK_CANVAS_SERVICE_GRACE_SECONDS changes it).</summary>
    public static TimeSpan Grace = TimeSpan.FromSeconds(30);
    /// <summary>How long a service has to answer Open.</summary>
    public static TimeSpan OpenTimeout = TimeSpan.FromSeconds(15);
    /// <summary>A one-time code works this long.</summary>
    public const int CodeMinutes = 10;

    public static string NameOf(string packageId) => $"{packageId}-service";
    public static string Stream(string packageId) => $"canvas-service-{packageId}";

    readonly Db _db;
    readonly IEventStore _store;
    readonly CanvasRegistry _registry;
    readonly Canvases _canvases;
    readonly CanvasActions _actions;
    readonly IHubContext<CanvasHub> _hub;
    readonly Realtime _rt;
    readonly ILogger<CanvasServices> _log;
    readonly ConcurrentDictionary<string, string> _online = new();          // package → connection
    readonly IDisposable _sub;
    readonly long _startedAt = Db.Now();

    /// <summary>Whether this server takes canvas services at all (COWORK_CANVAS_SERVICES=off turns them off: service packages can't be
    /// installed, and the canvas hub turns every service away).</summary>
    public bool Enabled { get; }

    public CanvasServices(Db db, IEventStore store, CanvasRegistry registry, Canvases canvases, CanvasActions actions, IHubContext<CanvasHub> hub, Realtime rt,
        IConfiguration config, ILogger<CanvasServices> log)
    {
        _db = db; _store = store; _registry = registry; _canvases = canvases; _actions = actions; _hub = hub; _rt = rt; _log = log;
        Enabled = !string.Equals(config["COWORK_CANVAS_SERVICES"], "off", StringComparison.OrdinalIgnoreCase);
        _sub = store.Subscribe(OnCommitted);
    }

    public void Dispose() => _sub.Dispose();

    public bool IsOnline(string packageId) => _online.ContainsKey(packageId);
    /// <summary>Whether this connection is the one its package's service declared on.</summary>
    public bool Declared(string packageId, string connection) => _online.TryGetValue(packageId, out var c) && c == connection;

    /// <summary>The service kind a canvas is of, or null for any other kind.</summary>
    public ServiceCanvas? KindOf(string kind) => _registry.Find(kind) as ServiceCanvas;

    // ---- the service connects, and drops ----

    /// <summary>Connect canvas service: what it declares must be its installed package's canvas.json, in a protocol version this server speaks.
    /// Records CanvasServiceConnected and remembers the connection; or says why not.</summary>
    public CanvasServiceDeclared Connect(string packageId, string connection, CanvasServiceDeclare d)
    {
        CanvasServiceDeclared No(string why) => new(false, why, CanvasProtocol.Version, CanvasProtocol.Features);
        var name = NameOf(packageId);
        if (!Enabled) return No("This server doesn't take canvas services (COWORK_CANVAS_SERVICES is off).");
        if (d.Protocol != CanvasProtocol.Version)
            return No($"{name} speaks version {d.Protocol} of the canvas protocol, and this server speaks version {CanvasProtocol.Version}: update {(d.Protocol < CanvasProtocol.Version ? name : "CoWork")}.");
        var kind = _registry.Find(packageId) as ServiceCanvas;
        if (kind is null || kind.Declaration.Package is not { Removed: false } installed) return No($"The {packageId} package isn't installed on this server.");
        string? installedJson;
        using (var c = _db.Open()) installedJson = c.ExecuteScalar<string?>("SELECT manifest FROM canvas_packages WHERE id=@packageId AND status='installed'", new { packageId });
        JsonNode? declared;
        try { declared = JsonNode.Parse(d.Manifest.GetRawText()); } catch (JsonException) { declared = null; }
        var declaredVersion = (string?)(declared as JsonObject)?["version"];
        if ((string?)(declared as JsonObject)?["id"] != packageId)
            return No($"{name} declares the package {(string?)(declared as JsonObject)?["id"] ?? "(no id)"}, but its token is for {packageId}.");
        if (declaredVersion != installed.Version)
            return No($"{name} serves {packageId} {declaredVersion}, and {packageId} {installed.Version} is installed: run the service that matches the package, or install the package it serves.");
        if (installedJson is null || !JsonNode.DeepEquals(declared, JsonNode.Parse(installedJson)))
            return No($"{name}'s canvas.json for {packageId} {installed.Version} isn't the one an admin installed: run the service that matches the package.");
        _store.Append([new NewEvent(Stream(packageId), "CanvasServiceConnected", new { packageId, version = installed.Version, protocol = d.Protocol })]);
        _online[packageId] = connection;
        _ = _rt.ToAll(CanvasPackagesApi.Changed);
        _ = Task.Run(() => OpenAll(packageId));
        return new(true, null, CanvasProtocol.Version, CanvasProtocol.Features);
    }

    /// <summary>The service's connection dropped: CanvasServiceDisconnected; what it was carrying out fails, since nothing will say whether it happened.</summary>
    public void Disconnected(string packageId, string connection)
    {
        if (!(_online.TryGetValue(packageId, out var c) && c == connection && _online.TryRemove(packageId, out _))) return;
        _store.Append([new NewEvent(Stream(packageId), "CanvasServiceDisconnected", new { packageId })]);
        FailStarted(packageId, $"{NameOf(packageId)} went away while it ran: read the canvas to see whether it happened.");
        _ = _rt.ToAll(CanvasPackagesApi.Changed);
    }

    /// <summary>Its package was removed: its token stops working and its connection is told so.</summary>
    public async Task Revoke(string packageId)
    {
        if (_online.TryRemove(packageId, out var conn)) try { await _hub.Clients.Client(conn).SendAsync(CanvasProtocol.Revoked); } catch (Exception) { }
    }

    /// <summary>Canvas service grace, an automation (every second, from <see cref="CanvasServiceGrace"/>; tests pass the time): an enrolled
    /// service gone longer than <see cref="Grace"/> is offline, CanvasServiceWentOffline, and canvases of its kind say they wait for it.</summary>
    public void CheckGone(long now)
    {
        var cutoff = now - (long)Grace.TotalMilliseconds;
        var went = new List<string>();
        _store.Append(ctx =>
        {
            went.Clear();
            var evs = new List<NewEvent>();
            foreach (var s in ctx.Query<CanvasServiceRow>("SELECT package_id AS PackageId, enrolled_at AS EnrolledAt, last_seen AS LastSeen FROM canvas_services WHERE removed=0 AND enrolled_at IS NOT NULL AND offline_since IS NULL"))
            {
                if (IsOnline(s.PackageId)) continue;
                var since = Math.Max(s.LastSeen ?? s.EnrolledAt ?? 0, _startedAt);
                if (since > cutoff) continue;
                went.Add(s.PackageId);
                evs.Add(new NewEvent(Stream(s.PackageId), "CanvasServiceWentOffline", new { packageId = s.PackageId, since }));
            }
            return evs;
        });
        if (went.Count > 0) _ = _rt.ToAll(CanvasPackagesApi.Changed);
    }

    void FailStarted(string packageId, string why)
    {
        List<long> started;
        using (var c = _db.Open()) started = c.Query<long>("SELECT id FROM canvas_actions WHERE state='started' AND kind=@packageId", new { packageId }).ToList();
        foreach (var id in started) _actions.Record(id, false, why, "gone");
    }

    // ---- Open, Act, Close ----

    void OnCommitted(IReadOnlyList<StoredEvent> batch)
    {
        foreach (var e in batch)
        {
            if (e.Type is not ("CanvasOpened" or "CanvasClosed") || KindOf(e.Str("kind") ?? KindOfCanvas(e.Long("canvasId")) ?? "") is not { } kind || !IsOnline(kind.PackageId)) continue;
            var id = e.Long("canvasId");
            _ = Task.Run(() => e.Type == "CanvasOpened" ? Open(kind, id) : Close(kind, id));
        }
    }

    string? KindOfCanvas(long canvasId) { using var c = _db.Open(); return c.ExecuteScalar<string?>("SELECT kind FROM canvases WHERE id=@canvasId", new { canvasId }); }

    async Task OpenAll(string packageId)
    {
        if (KindOf(packageId) is not { } kind) return;
        List<long> open;
        // an archived thread's canvases stay as they ended: their service isn't asked for their state again
        using (var c = _db.Open())
            open = c.Query<long>("SELECT cv.id FROM canvases cv JOIN threads t ON t.root_id=cv.thread_id WHERE cv.kind=@packageId AND cv.status='open' AND t.archived_at IS NULL ORDER BY cv.id",
                new { packageId }).ToList();
        foreach (var id in open) await Open(kind, id);
    }

    /// <summary>Asks the service for an open canvas's state now; a state that differs from the canvas's becomes Change canvas state, as the service,
    /// against the version Open was sent at (if the service pushed a state meanwhile, that one stands).</summary>
    public async Task Open(ServiceCanvas kind, long canvasId)
    {
        if (!_online.TryGetValue(kind.PackageId, out var conn)) return;
        CanvasRow? row;
        CanvasServiceMember? by;
        using (var c = _db.Open()) { row = Canvases.Find(c, canvasId); by = row is null ? null : Member(c, row.OpenedBy); }
        if (row is not { Status: "open" }) return;
        CanvasServiceState answer;
        try
        {
            using var cts = new CancellationTokenSource(OpenTimeout);
            answer = await _hub.Clients.Client(conn).InvokeAsync<CanvasServiceState>(CanvasProtocol.Open,
                new CanvasServiceOpen(canvasId, row.Kind, JsonDocument.Parse(row.Input).RootElement.Clone(), by, row.Version), cts.Token);
        }
        catch (Exception e) { _log.LogWarning(e, "{Service} didn't answer Open for canvas {Canvas}", kind.Declaration.Service, canvasId); return; }
        if (answer.Problem is { } problem) { _log.LogInformation("{Service} has no state for canvas {Canvas}: {Problem}", kind.Declaration.Service, canvasId, problem); return; }
        if (answer.State is not { } state) return;
        var next = JsonNode.Parse(state.GetRawText());
        if (JsonNode.DeepEquals(next, row.State is null ? null : JsonNode.Parse(row.State))) return;
        using (var c = _db.Open()) if (Canvases.Find(c, canvasId) is not { Status: "open" }) return;
        // the answer is the state as of the version Open was sent at: only the service changes its kind's state, so a newer version is one it
        // pushed since, which its answer mustn't undo
        try { _canvases.ChangeState(canvasId, CanvasActor.OfService(kind.PackageId), new JsonArray(new JsonObject { ["op"] = "replace", ["path"] = "", ["value"] = next?.DeepClone() }), row.Version); }
        catch (CanvasRefusedException e) when (e.Stale) { _log.LogInformation("{Service} pushed canvas {Canvas}'s state while it answered Open: its push stands", kind.Declaration.Service, canvasId); }
        catch (CanvasRefusedException e) { _log.LogWarning("{Service}'s state for canvas {Canvas} was refused: {Why}", kind.Declaration.Service, canvasId, e.Message); }
    }

    /// <summary>Sends a started action to its service, once. False when the service isn't connected (the action then fails as gone).</summary>
    public async Task<bool> Act(ServiceCanvas kind, CanvasActionRow a)
    {
        if (!_online.TryGetValue(kind.PackageId, out var conn)) return false;
        CanvasServiceAct msg;
        using (var c = _db.Open())
        {
            var row = Canvases.Find(c, a.CanvasId);
            if (row is null) return false;
            var canvas = new JsonObject
            {
                ["title"] = row.Title, ["version"] = row.Version, ["input"] = JsonNode.Parse(row.Input), ["state"] = row.State is null ? null : JsonNode.Parse(row.State),
            };
            msg = new CanvasServiceAct(a.CanvasId, CanvasActions.RequestIdOf(a.Id), a.Kind, a.Action, JsonDocument.Parse(a.Input ?? "{}").RootElement.Clone(),
                JsonDocument.Parse(canvas.ToJsonString()).RootElement.Clone(), Member(c, a.RequestedBy), a.Behalf is { } b ? Member(c, b) : null,
                a.AnsweredBy is { } y ? Member(c, y) : null);
        }
        try { await _hub.Clients.Client(conn).SendAsync(CanvasProtocol.Act, msg); return true; }
        catch (Exception e) { _log.LogWarning(e, "couldn't send action {Action} to {Service}", a.Id, kind.Declaration.Service); return false; }
    }

    async Task Close(ServiceCanvas kind, long canvasId)
    {
        if (!_online.TryGetValue(kind.PackageId, out var conn)) return;
        try { await _hub.Clients.Client(conn).SendAsync(CanvasProtocol.Close, new CanvasServiceClose(canvasId)); } catch (Exception) { }
    }

    // ---- what the service says, as commands ----

    /// <summary>PushState: Change canvas state, as the service, on a canvas of its own kind.</summary>
    public CanvasServicePushed Push(string packageId, CanvasServicePush p)
    {
        using (var c = _db.Open())
            if (Canvases.Find(c, p.CanvasId) is not { } row || row.Kind != packageId)
                return new(false, 0, $"There's no canvas {p.CanvasId} of {packageId}'s kind.");
        try
        {
            var v = _canvases.ChangeState(p.CanvasId, CanvasActor.OfService(packageId), JsonNode.Parse(p.Patch.GetRawText()), p.IfVersion);
            return new(true, v);
        }
        catch (CanvasRefusedException e) { return new(false, e.Version ?? 0, e.Message, Stale: e.Stale); }
    }

    /// <summary>Outcome: Record action outcome, for an action on a canvas of its own kind that it was sent.</summary>
    public bool Outcome(string packageId, CanvasServiceOutcome o)
    {
        if (CanvasActions.IdOf(o.RequestId) is not { } id) return false;
        using (var c = _db.Open())
            if (CanvasActions.Find(c, id) is not { } a || a.Kind != packageId || a.CanvasId != o.CanvasId || a.State != CanvasActions.Started) return false;
        return _actions.Record(id, o.Ok, string.IsNullOrWhiteSpace(o.Text) ? (o.Ok ? "Done." : "It didn't happen.") : o.Text.Trim());
    }

    static CanvasServiceMember? Member(SqliteConnection c, long id) =>
        Q.Member(c, id) is { } m ? new CanvasServiceMember(m.Id, m.Handle, m.DisplayName, m.Kind == "agent") : null;

    // ---- reading the Canvas services view ----

    public static CanvasServiceRow? Find(SqliteConnection c, string packageId) =>
        c.QueryFirstOrDefault<CanvasServiceRow>(@"SELECT package_id AS PackageId, name AS Name, host AS Host, code_expires AS CodeExpires, enrolled_at AS EnrolledAt,
            connected_at AS ConnectedAt, last_seen AS LastSeen, offline_since AS OfflineSince, version AS Version, protocol AS Protocol, removed AS Removed
            FROM canvas_services WHERE package_id=@packageId", new { packageId });

    /// <summary>A one-time code for a service package's service: its hash goes in the secrets, CanvasServiceCodeIssued in its stream. Run inside
    /// the decision that installs the package, or on its own for a new code.</summary>
    public static NewEvent IssueCode(IDecisionContext d, string packageId, string code, long by)
    {
        d.Execute("INSERT INTO canvas_service_secrets(package_id, code_hash, token_hash) VALUES (@packageId,@h,NULL) ON CONFLICT(package_id) DO UPDATE SET code_hash=@h",
            new { packageId, h = Tokens.Hash(code) });
        return new NewEvent(Stream(packageId), "CanvasServiceCodeIssued", new { packageId, name = NameOf(packageId), expiresAt = Db.Now() + CodeMinutes * 60_000 }, by);
    }
}

/// <summary>
/// The canvas hub (/hubs/canvas): where canvas services connect out, with their token (checked in middleware; its package is in the
/// connection's items). A service may only declare its own package, push state to and answer for canvases of its own kind. What it says comes
/// in as commands: Declare is Connect canvas service, PushState is Change canvas state, Outcome is Record action outcome.
/// </summary>
public sealed class CanvasHub(CanvasServices services) : Hub
{
    string PackageId => (string)Context.GetHttpContext()!.Items["canvasPackage"]!;

    public CanvasServiceDeclared Declare(CanvasServiceDeclare d)
    {
        // refused, it stays connected but serves nothing: it reads why, and stops
        return services.Connect(PackageId, Context.ConnectionId, d);
    }

    public CanvasServicePushed PushState(CanvasServicePush p) =>
        services.Declared(PackageId, Context.ConnectionId) ? services.Push(PackageId, p) : new(false, 0, "Declare the package first.");

    public bool Outcome(CanvasServiceOutcome o) => services.Declared(PackageId, Context.ConnectionId) && services.Outcome(PackageId, o);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        services.Disconnected(PackageId, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Canvas service grace, every second (<see cref="CanvasServices.CheckGone"/>).</summary>
public sealed class CanvasServiceGrace(CanvasServices services, ILogger<CanvasServiceGrace> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(ct))
            try { services.CheckGone(Db.Now()); }
            catch (Exception e) { log.LogWarning(e, "couldn't check the canvas services"); }
    }
}

/// <summary>
/// The Canvas services view, inline (<c>canvas_services</c>), from canvas-service-{package}: a code issued, the service enrolled, connected,
/// disconnected, gone offline; and its package removed (CanvasPackageRemoved).
/// </summary>
public sealed class CanvasServiceProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CanvasServiceCodeIssued":
                x.Execute(@"INSERT INTO canvas_services(package_id, name, code_expires) VALUES (@p,@name,@exp)
                    ON CONFLICT(package_id) DO UPDATE SET code_expires=excluded.code_expires, removed=0",
                    new { p = e.Str("packageId"), name = e.Str("name") ?? CanvasServices.NameOf(e.Str("packageId")!), exp = e.Long("expiresAt") });
                break;
            case "CanvasServiceEnrolled":
                x.Execute("UPDATE canvas_services SET host=@host, enrolled_at=@at, code_expires=NULL WHERE package_id=@p", new { p = e.Str("packageId"), host = e.Str("host"), at = e.OccurredAt });
                break;
            case "CanvasServiceConnected":
                x.Execute("UPDATE canvas_services SET connected_at=@at, last_seen=@at, offline_since=NULL, version=@v, protocol=@protocol WHERE package_id=@p",
                    new { p = e.Str("packageId"), at = e.OccurredAt, v = e.Str("version"), protocol = e.LongOrNull("protocol") });
                break;
            case "CanvasServiceDisconnected":
                x.Execute("UPDATE canvas_services SET last_seen=@at WHERE package_id=@p", new { p = e.Str("packageId"), at = e.OccurredAt });
                break;
            case "CanvasServiceWentOffline":
                x.Execute("UPDATE canvas_services SET offline_since=@since WHERE package_id=@p", new { p = e.Str("packageId"), since = e.Long("since") });
                break;
            case "CanvasPackageRemoved":
                x.Execute("UPDATE canvas_services SET removed=1, code_expires=NULL WHERE package_id=@p", new { p = e.Str("packageId") });
                break;
        }
    }
}
