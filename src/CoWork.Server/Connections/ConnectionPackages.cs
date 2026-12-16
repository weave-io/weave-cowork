using System.Text;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// The connection packages this server has (Connections; ideas/connection-packages): those that ship with CoWork (Linear), embedded in the
/// server as the canvas's Plan and Diagram are, then those an admin installed (the Connection packages view, read again after each
/// ConnectionPackageInstalled or ConnectionPackageRemoved). Each package declares one connection kind, a <see cref="PackageKind"/>, kept for as
/// long as the same install stands, so its tokens and its one-refresh-at-a-time gate stay with it. Configuration can move every address a
/// package declares to a stand-in for its service (<c>COWORK_CONNECTIONPACKAGES__{id}__ORIGIN</c>), as the live checks and tests do.
/// </summary>
public sealed class ConnectionPackages : IDisposable
{
    const string Prefix = "CoWork.Server.ConnectionPackages/";
    static readonly string[] Changes = ["ConnectionPackageInstalled", "ConnectionPackageRemoved"];
    readonly ConnectionSecrets _secrets;
    readonly ConnectionServices? _services;
    readonly IHttpClientFactory? _http;
    readonly IConfiguration? _cfg;
    readonly Db? _db;
    readonly IDisposable? _sub;
    readonly IReadOnlyList<IPackageKind> _shipped;
    readonly Dictionary<string, IPackageKind> _read = new(StringComparer.Ordinal);    // each install's kind, by its id and position
    volatile IReadOnlyList<IPackageKind> _installed = [];

    public ConnectionPackages(IEnumerable<ConnectionPackage> shipped, ConnectionSecrets secrets, IHttpClientFactory? http = null, IConfiguration? cfg = null,
        Db? db = null, IEventStore? store = null, ConnectionServices? services = null)
    {
        (_secrets, _http, _cfg, _db, _services) = (secrets, http, cfg, db, services);
        _shipped = shipped.Select(KindOf).ToList();
        Reload();
        _sub = store?.Subscribe(events => { if (events.Any(e => Changes.Contains(e.Type))) Reload(); });
    }

    /// <summary>A package's kind: one its connection service carries out, or one over its hosted MCP server.</summary>
    IPackageKind KindOf(ConnectionPackage p) => p.Service
        ? new ServiceKind(p, _services ?? throw new InvalidOperationException("This server takes no connection services."))
        : new PackageKind(Moved(p), _secrets, _http);

    /// <summary>The package with its addresses moved to a stand-in, as configuration says: <c>COWORK_CONNECTIONPACKAGES__{id}__ORIGIN</c> moves
    /// every address (keeping each path), and <c>COWORK_CONNECTIONPACKAGES__{id}__MCP__{server}</c> one MCP server's to a whole address (for a
    /// package whose servers share a path on different hosts). A package id's hyphens may be written as underscores (google_docs).</summary>
    ConnectionPackage Moved(ConnectionPackage p)
    {
        string? Setting(string rest) => _cfg?[$"COWORK_CONNECTIONPACKAGES:{p.Id}:{rest}"] is { Length: > 0 } v ? v
            : _cfg?[$"COWORK_CONNECTIONPACKAGES:{p.Id.Replace('-', '_')}:{rest}"] is { Length: > 0 } w ? w : null;
        if (Setting("ORIGIN") is { } origin) p = p.At(origin);
        return p with { Mcp = p.Mcp.Select(s => Setting($"MCP:{s.Name}") is { } url ? s with { Url = url } : s).ToList() };
    }

    /// <summary>Every kind the packages declare: those that ship with CoWork, then the installed ones.</summary>
    public IReadOnlyList<IPackageKind> Kinds => [.. _shipped, .. _installed];

    public IPackageKind? Find(string id) => Kinds.FirstOrDefault(k => k.Id == id);
    public bool ShipsWithCoWork(string id) => _shipped.Any(k => k.Id == id);

    sealed class Row
    {
        public string Id { get; set; } = ""; public string Manifest { get; set; } = ""; public string? Icon { get; set; } public long Position { get; set; }
    }

    /// <summary>Reads the Connection packages view again: an install CoWork can no longer read (a format it no longer reads) is left out.</summary>
    public void Reload()
    {
        if (_db is null) return;
        lock (_read)
        {
            using var c = _db.Open();
            var rows = c.Query<Row>("SELECT id AS Id, manifest AS Manifest, icon AS Icon, position AS Position FROM connection_packages WHERE status='installed' ORDER BY id").ToList();
            var list = new List<IPackageKind>();
            foreach (var r in rows)
            {
                var key = $"{r.Id}@{r.Position}";
                if (!_read.TryGetValue(key, out var kind))
                {
                    var files = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["connection.json"] = Encoding.UTF8.GetBytes(r.Manifest) };
                    if (r.Icon is not null) files["icon.svg"] = Encoding.UTF8.GetBytes(r.Icon);
                    try { kind = KindOf(ConnectionManifest.Read(files, shipsWithCoWork: false)); }
                    catch (Exception e) when (e is ConnectionManifestException or InvalidOperationException) { continue; }
                    _read[key] = kind;
                }
                list.Add(kind);
            }
            _installed = list;
        }
    }

    public void Dispose() => _sub?.Dispose();

    /// <summary>The packages that ship with CoWork, read and checked from the server's own resources: a package that can't be read stops the
    /// server, since it is CoWork's own.</summary>
    public static IReadOnlyList<ConnectionPackage> ReadShipped()
    {
        var asm = typeof(ConnectionPackages).Assembly;
        var byPackage = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            var rest = name[Prefix.Length..].Replace('\\', '/');
            var slash = rest.IndexOf('/');
            if (slash <= 0) continue;
            using var s = asm.GetManifestResourceStream(name)!; using var ms = new MemoryStream(); s.CopyTo(ms);
            (byPackage.TryGetValue(rest[..slash], out var files) ? files : byPackage[rest[..slash]] = new(StringComparer.Ordinal))[rest[(slash + 1)..]] = ms.ToArray();
        }
        return byPackage.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => ConnectionManifest.Read(p.Value, shipsWithCoWork: true)).ToList();
    }
}
