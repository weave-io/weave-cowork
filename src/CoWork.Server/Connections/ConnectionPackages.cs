namespace CoWork.Server;

/// <summary>
/// The connection packages this server has (Connections; ideas/connection-packages): those that ship with CoWork (Linear), embedded in the
/// server as the canvas's Plan and Diagram are, each a folder with its connection.json and icon. Each package declares one connection kind, a
/// <see cref="PackageKind"/>. Configuration can move every address a package declares to a stand-in for its service
/// (<c>COWORK_CONNECTIONPACKAGES__{id}__ORIGIN</c>), as the live checks and tests do.
/// </summary>
public sealed class ConnectionPackages
{
    const string Prefix = "CoWork.Server.ConnectionPackages/";
    readonly IReadOnlyList<PackageKind> _kinds;

    public ConnectionPackages(IEnumerable<ConnectionPackage> shipped, ConnectionSecrets secrets, IHttpClientFactory? http = null, IConfiguration? cfg = null)
    {
        _kinds = shipped.Select(p => cfg?[$"COWORK_CONNECTIONPACKAGES:{p.Id}:ORIGIN"] is { Length: > 0 } origin ? p.At(origin) : p)
            .Select(p => new PackageKind(p, secrets, http)).ToList();
    }

    /// <summary>Every kind the packages declare.</summary>
    public IReadOnlyList<PackageKind> Kinds => _kinds;

    public bool ShipsWithCoWork(string id) => _kinds.Any(k => k.Id == id && k.Package.ShipsWithCoWork);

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
