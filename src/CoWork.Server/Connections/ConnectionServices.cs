using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One connection service as the Connection services view has it.</summary>
public sealed class ConnectionServiceRow
{
    public string PackageId { get; set; } = ""; public string Name { get; set; } = ""; public string? Host { get; set; }
    public long? CodeExpires { get; set; } public long? EnrolledAt { get; set; } public long? ConnectedAt { get; set; } public long? LastSeen { get; set; }
    public long? OfflineSince { get; set; } public string? Version { get; set; } public int? Protocol { get; set; } public int Removed { get; set; }

    /// <summary>How people see it: it hasn't connected yet, it's online, or it's offline (gone longer than the grace period).</summary>
    public string Status => OfflineSince is not null ? "offline" : ConnectedAt is null ? "waiting" : "online";
}

/// <summary>
/// The connection services (Connections; connection packages, slice 2): which are connected (in memory, like the pools and canvas services), the
/// Connection services view (<c>connection_services</c>, from connection-service-{package}), and CoWork's side of the connection protocol
/// (<see cref="ConnectionProtocol"/>): it asks a service which account it acts as (Account), what it reaches (Reach), which resources a call
/// touches (Place), and to carry out a call it allowed (Call), each a client result with a time limit. A service that isn't connected answers
/// nothing: what was asked fails with a sentence that says since when it's been gone.
/// </summary>
public sealed class ConnectionServices
{
    /// <summary>How long a connection service may be gone before it's offline, as for a pool (COWORK_CONNECTION_SERVICE_GRACE_SECONDS changes it).</summary>
    public static TimeSpan Grace = TimeSpan.FromSeconds(30);
    /// <summary>How long a service has to answer Account, Reach or Place.</summary>
    public static TimeSpan AskTimeout = TimeSpan.FromSeconds(15);
    /// <summary>How long a service has to carry out a call.</summary>
    public static TimeSpan CallTimeout = TimeSpan.FromSeconds(60);
    /// <summary>A one-time code works this long.</summary>
    public const int CodeMinutes = 10;

    public static string Stream(string packageId) => $"connection-service-{packageId}";

    readonly Db _db;
    readonly IEventStore _store;
    readonly IHubContext<ConnectionHub> _hub;
    readonly ILogger<ConnectionServices> _log;
    readonly ConcurrentDictionary<string, string> _online = new();          // package → connection
    readonly long _startedAt = Db.Now();

    public ConnectionServices(Db db, IEventStore store, IHubContext<ConnectionHub> hub, ILogger<ConnectionServices> log)
    {
        _db = db; _store = store; _hub = hub; _log = log;
    }

    public bool IsOnline(string packageId) => _online.ContainsKey(packageId);
    /// <summary>Whether this connection is the one its package's service declared on.</summary>
    public bool Declared(string packageId, string connection) => _online.TryGetValue(packageId, out var c) && c == connection;

    // ---- the service connects, and drops ----

    /// <summary>Connect connection service: what it declares must be its installed package's connection.json, in a protocol version this server
    /// speaks. Records ConnectionServiceConnected and remembers the connection; or says why not.</summary>
    public ConnectionServiceDeclared Connect(string packageId, string connection, ConnectionServiceDeclare d)
    {
        ConnectionServiceDeclared No(string why) => new(false, why, ConnectionProtocol.Version, ConnectionProtocol.Features);
        var name = $"{packageId}-service";
        if (d.Protocol != ConnectionProtocol.Version)
            return No($"{name} speaks version {d.Protocol} of the connection protocol, and this server speaks version {ConnectionProtocol.Version}: update {(d.Protocol < ConnectionProtocol.Version ? name : "CoWork")}.");
        (string Manifest, string Version)? installed;
        using (var c = _db.Open())
            installed = c.QueryFirstOrDefault<(string, string)?>("SELECT manifest, version FROM connection_packages WHERE id=@packageId AND status='installed'", new { packageId });
        if (installed is not { } i) return No($"The {packageId} package isn't installed on this server.");
        JsonNode? declared;
        try { declared = JsonNode.Parse(d.Manifest.GetRawText()); } catch (JsonException) { declared = null; }
        var declaredId = (string?)(declared as JsonObject)?["id"];
        var declaredVersion = (string?)(declared as JsonObject)?["version"];
        if (declaredId != packageId) return No($"{name} declares the package {declaredId ?? "(no id)"}, but its token is for {packageId}.");
        if (declaredVersion != i.Version)
            return No($"{name} serves {packageId} {declaredVersion}, and {packageId} {i.Version} is installed: run the service that matches the package, or install the package it serves.");
        if (!JsonNode.DeepEquals(declared, JsonNode.Parse(i.Manifest)))
            return No($"{name}'s connection.json for {packageId} {i.Version} isn't the one an admin installed: run the service that matches the package.");
        _store.Append([new NewEvent(Stream(packageId), "ConnectionServiceConnected", new { packageId, version = i.Version, protocol = d.Protocol })]);
        _online[packageId] = connection;
        return new(true, null, ConnectionProtocol.Version, ConnectionProtocol.Features);
    }

    /// <summary>The service's connection dropped: ConnectionServiceDisconnected. A call it was carrying out fails where it was waited for.</summary>
    public void Disconnected(string packageId, string connection)
    {
        if (!(_online.TryGetValue(packageId, out var c) && c == connection && _online.TryRemove(packageId, out _))) return;
        _store.Append([new NewEvent(Stream(packageId), "ConnectionServiceDisconnected", new { packageId })]);
    }

    /// <summary>Its package was removed: its token stops working and its connection is told so.</summary>
    public async Task Revoke(string packageId)
    {
        if (_online.TryRemove(packageId, out var conn)) try { await _hub.Clients.Client(conn).SendAsync(ConnectionProtocol.Revoked); } catch (Exception) { }
    }

    /// <summary>Connection service grace, an automation (every second, from <see cref="ConnectionServiceGrace"/>; tests pass the time): an
    /// enrolled service gone longer than <see cref="Grace"/> is offline, ConnectionServiceWentOffline.</summary>
    public void CheckGone(long now)
    {
        var cutoff = now - (long)Grace.TotalMilliseconds;
        _store.Append(ctx =>
        {
            var evs = new List<NewEvent>();
            foreach (var s in ctx.Query<ConnectionServiceRow>("SELECT package_id AS PackageId, enrolled_at AS EnrolledAt, last_seen AS LastSeen FROM connection_services WHERE removed=0 AND enrolled_at IS NOT NULL AND offline_since IS NULL"))
            {
                if (IsOnline(s.PackageId)) continue;
                var since = Math.Max(s.LastSeen ?? s.EnrolledAt ?? 0, _startedAt);
                if (since > cutoff) continue;
                evs.Add(new NewEvent(Stream(s.PackageId), "ConnectionServiceWentOffline", new { packageId = s.PackageId, since }));
            }
            return evs;
        });
    }

    // ---- asking the service ----

    /// <summary>Why a service can't be asked now, in a sentence people and agents read: it hasn't connected yet, or since when it's been gone.</summary>
    public string Gone(string packageId)
    {
        using var c = _db.Open();
        var row = Find(c, packageId);
        var name = row?.Name ?? $"{packageId}-service";
        if (row?.OfflineSince is { } since) return $"{name} has been offline since {Time(since)}.";
        if (row?.LastSeen is { } seen && row.ConnectedAt is not null) return $"{name} isn't connected (it was last seen at {Time(seen)}).";
        return $"{name} hasn't connected yet: an admin starts it with its one-time code.";
    }

    static string Time(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("HH:mm") + " UTC";

    async Task<T> Ask<T>(string packageId, string method, object message, TimeSpan timeout, CancellationToken ct)
    {
        if (!_online.TryGetValue(packageId, out var conn)) throw new ConnectionException(Gone(packageId));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try { return await _hub.Clients.Client(conn).InvokeAsync<T>(method, message, cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new ConnectionException($"{packageId}-service didn't answer {method} within {timeout.TotalSeconds:0} s."); }
        catch (Exception e) when (e is not OperationCanceledException and not ConnectionException)
        {
            _log.LogWarning(e, "{Package}-service failed {Method}", packageId, method);
            throw new ConnectionException(_online.ContainsKey(packageId) ? $"{packageId}-service couldn't answer {method} ({e.Message})." : Gone(packageId));
        }
    }

    /// <summary>Account: the account the service acts as, in the system it reaches.</summary>
    public async Task<ConnectedAccount> AccountAsync(string packageId, CancellationToken ct)
    {
        var a = await Ask<ConnectionServiceAccount>(packageId, ConnectionProtocol.Account, new ConnectionServiceAccountRequest(), AskTimeout, ct);
        if (a.Problem is { } why) throw new ConnectionException($"{packageId}-service says: {why}");
        if (string.IsNullOrWhiteSpace(a.Id)) throw new ConnectionException($"{packageId}-service didn't say which account it acts as.");
        return new ConnectedAccount(string.IsNullOrWhiteSpace(a.Name) ? a.Id : a.Name.Trim(), a.Id.Trim());
    }

    /// <summary>Reach: what the service reaches, each resource's id, name and key.</summary>
    public async Task<IReadOnlyList<Resource>> ReachAsync(string packageId, CancellationToken ct)
    {
        var r = await Ask<ConnectionServiceReach>(packageId, ConnectionProtocol.Reach, new ConnectionServiceReachRequest(), AskTimeout, ct);
        if (r.Problem is { } why) throw new ConnectionException($"{packageId}-service says: {why}");
        return (r.Resources ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Id) && x.Id != Resource.AccountWideId)
            .Select(x => new Resource(x.Id, string.IsNullOrWhiteSpace(x.Name) ? x.Id : x.Name, null, false, x.Key))
            .DistinctBy(x => x.Id).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Place: the ids of the resources a call touches, for a tool its package says the service places.</summary>
    public async Task<IReadOnlyList<string>> PlaceAsync(string packageId, string tool, JsonObject arguments, CancellationToken ct)
    {
        var p = await Ask<ConnectionServicePlaced>(packageId, ConnectionProtocol.Place,
            new ConnectionServicePlace(tool, JsonDocument.Parse(arguments.ToJsonString()).RootElement.Clone()), AskTimeout, ct);
        if (p.Problem is { } why && (p.Resources ?? []).Length == 0) throw new ConnectionException($"{packageId}-service says: {why}");
        return (p.Resources ?? []).Where(r => !string.IsNullOrWhiteSpace(r)).Distinct().ToList();
    }

    /// <summary>Call: a call the tool gateway allowed, with who asked already in its arguments.</summary>
    public Task<ConnectionServiceResult> CallAsync(string packageId, ConnectionServiceCall call, CancellationToken ct) =>
        Ask<ConnectionServiceResult>(packageId, ConnectionProtocol.Call, call, CallTimeout, ct);

    /// <summary>A member, as a service hears of them.</summary>
    public static ConnectionServiceMember? Member(SqliteConnection c, long? id) =>
        id is { } m && Q.Member(c, m) is { } x ? new ConnectionServiceMember(x.Id, x.Handle, x.DisplayName, x.Kind == "agent") : null;

    // ---- reading the Connection services view ----

    public static ConnectionServiceRow? Find(SqliteConnection c, string packageId) =>
        c.QueryFirstOrDefault<ConnectionServiceRow>(@"SELECT package_id AS PackageId, name AS Name, host AS Host, code_expires AS CodeExpires, enrolled_at AS EnrolledAt,
            connected_at AS ConnectedAt, last_seen AS LastSeen, offline_since AS OfflineSince, version AS Version, protocol AS Protocol, removed AS Removed
            FROM connection_services WHERE package_id=@packageId", new { packageId });

    /// <summary>A one-time code for a service package's service: its hash goes in the secrets, ConnectionServiceCodeIssued in its stream. Run inside
    /// the decision that installs the package, or on its own for a new code.</summary>
    public static NewEvent IssueCode(IDecisionContext d, string packageId, string name, string code, long by)
    {
        d.Execute("INSERT INTO connection_service_secrets(package_id, code_hash, token_hash) VALUES (@packageId,@h,NULL) ON CONFLICT(package_id) DO UPDATE SET code_hash=@h",
            new { packageId, h = Tokens.Hash(code) });
        return new NewEvent(Stream(packageId), "ConnectionServiceCodeIssued", new { packageId, name, expiresAt = Db.Now() + CodeMinutes * 60_000 }, by);
    }
}

/// <summary>
/// The connection hub (/hubs/connections): where connection services connect out, with their token (checked in middleware; its package is in
/// the connection's items). A service may only declare its own package. Declare is Connect connection service; everything else is CoWork asking.
/// </summary>
public sealed class ConnectionHub(ConnectionServices services) : Hub
{
    string PackageId => (string)Context.GetHttpContext()!.Items["connectionPackage"]!;

    // refused, it stays connected but serves nothing: it reads why, and stops
    public ConnectionServiceDeclared Declare(ConnectionServiceDeclare d) => services.Connect(PackageId, Context.ConnectionId, d);

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        services.Disconnected(PackageId, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

/// <summary>Connection service grace, every second (<see cref="ConnectionServices.CheckGone"/>).</summary>
public sealed class ConnectionServiceGrace(ConnectionServices services, ILogger<ConnectionServiceGrace> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(ct))
            try { services.CheckGone(Db.Now()); }
            catch (Exception e) { log.LogWarning(e, "couldn't check the connection services"); }
    }
}

/// <summary>
/// The Connection services view, inline (<c>connection_services</c>), from connection-service-{package}: a code issued, the service enrolled,
/// connected, disconnected, gone offline; and its package removed (ConnectionPackageRemoved).
/// </summary>
public sealed class ConnectionServiceProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ConnectionServiceCodeIssued":
                x.Execute(@"INSERT INTO connection_services(package_id, name, code_expires) VALUES (@p,@name,@exp)
                    ON CONFLICT(package_id) DO UPDATE SET code_expires=excluded.code_expires, removed=0",
                    new { p = e.Str("packageId"), name = e.Str("name") ?? $"{e.Str("packageId")}-service", exp = e.Long("expiresAt") });
                break;
            case "ConnectionServiceEnrolled":
                x.Execute("UPDATE connection_services SET host=@host, enrolled_at=@at, code_expires=NULL WHERE package_id=@p", new { p = e.Str("packageId"), host = e.Str("host"), at = e.OccurredAt });
                break;
            case "ConnectionServiceConnected":
                x.Execute("UPDATE connection_services SET connected_at=@at, last_seen=@at, offline_since=NULL, version=@v, protocol=@protocol WHERE package_id=@p",
                    new { p = e.Str("packageId"), at = e.OccurredAt, v = e.Str("version"), protocol = e.LongOrNull("protocol") });
                break;
            case "ConnectionServiceDisconnected":
                x.Execute("UPDATE connection_services SET last_seen=@at WHERE package_id=@p", new { p = e.Str("packageId"), at = e.OccurredAt });
                break;
            case "ConnectionServiceWentOffline":
                x.Execute("UPDATE connection_services SET offline_since=@since WHERE package_id=@p", new { p = e.Str("packageId"), since = e.Long("since") });
                break;
            case "ConnectionPackageRemoved":
                x.Execute("UPDATE connection_services SET removed=1, code_expires=NULL WHERE package_id=@p", new { p = e.Str("packageId") });
                break;
        }
    }
}
