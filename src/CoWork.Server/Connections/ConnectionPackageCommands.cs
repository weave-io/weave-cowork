using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>A connection package command refused: nothing was recorded. <see cref="Problems"/> lists what's wrong with its connection.json.</summary>
public sealed class ConnectionPackageRefusedException(int status, string why, IReadOnlyList<string>? problems = null) : Exception(why)
{
    public int Status { get; } = status;
    public IReadOnlyList<string> Problems { get; } = problems ?? [];
}

/// <summary>
/// Install connection package and Remove connection package (docs/architecture/model/contexts/connections.c4, connectionPackages): an admin's
/// commands, checked by the API. A package is a .zip with <c>connection.json</c> (and an optional <c>icon.svg</c>) at its root or in its one
/// folder, and nothing else CoWork runs. Installing checks connection.json (<see cref="ConnectionManifest"/>) and records
/// ConnectionPackageInstalled in <c>connection-package-{id}</c>, with connection.json and the icon as they were installed; its kind is then one
/// more in Connect a service. Removing records ConnectionPackageRemoved, and is refused while a live connection uses its kind. A package that
/// ships with CoWork can't be installed over or removed. A package with its own connection service gets a one-time code for its service with
/// the install (ConnectionServiceCodeIssued, in connection-service-{id}), and removing it revokes the service's token.
/// </summary>
public sealed class ConnectionPackageCommands(IEventStore store, ConnectionPackages packages, ConnectionKinds kinds)
{
    public const long MostZipBytes = 1024 * 1024, MostUnzippedBytes = 1024 * 1024;
    public const int MostFiles = 20;

    public static string Stream(string packageId) => $"connection-package-{packageId}";

    /// <summary>A package's files from its .zip, by path; a package in one folder loses the folder's name.</summary>
    public static IReadOnlyDictionary<string, byte[]> Unzip(Stream zip)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            var entries = archive.Entries.Where(en => !en.FullName.EndsWith('/') && !en.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal)).ToList();
            if (entries.Count > MostFiles) throw new ConnectionPackageRefusedException(400, $"A connection package has at most {MostFiles} files; this one has {entries.Count}.");
            long total = 0;
            foreach (var en in entries)
            {
                var path = en.FullName.Replace('\\', '/');
                if (!ArtifactKinds.SafePath(path)) throw new ConnectionPackageRefusedException(400, $"“{path}” isn't a path a package can have.");
                using var s = en.Open(); using var ms = new MemoryStream();
                var buf = new byte[81920]; int n;
                while ((n = s.Read(buf)) > 0)
                {
                    total += n;
                    if (total > MostUnzippedBytes) throw new ConnectionPackageRefusedException(400, $"A connection package unzips to at most {MostUnzippedBytes / 1024 / 1024} MB.");
                    ms.Write(buf, 0, n);
                }
                files[path] = ms.ToArray();
            }
        }
        catch (InvalidDataException) { throw new ConnectionPackageRefusedException(400, "That isn't a .zip file."); }
        if (!files.ContainsKey("connection.json"))
        {
            var tops = files.Keys.Select(p => p.Split('/')[0]).Distinct().ToList();
            if (tops.Count == 1 && files.ContainsKey($"{tops[0]}/connection.json"))
                return files.ToDictionary(f => f.Key[(tops[0].Length + 1)..], f => f.Value, StringComparer.Ordinal);
            throw new ConnectionPackageRefusedException(400, "There's no connection.json at the package's root.");
        }
        return files;
    }

    /// <summary>What the package declares, checked as Install would check it; nothing is recorded.</summary>
    public ConnectionPackage Check(IReadOnlyDictionary<string, byte[]> files)
    {
        JsonNode? manifest;
        try { manifest = JsonNode.Parse(files["connection.json"]); }
        catch (System.Text.Json.JsonException e) { throw new ConnectionPackageRefusedException(400, "connection.json isn't JSON.", [e.Message]); }
        ConnectionPackage package;
        try { package = ConnectionManifest.Read(manifest, files, shipsWithCoWork: false); }
        catch (ConnectionManifestException e) { throw new ConnectionPackageRefusedException(400, "Its connection.json can't be used.", e.Problems); }
        if (packages.ShipsWithCoWork(package.Id)) throw new ConnectionPackageRefusedException(409, $"{package.Title} ships with CoWork, so it's always installed.");
        if (kinds.IsBuiltIn(package.Id)) throw new ConnectionPackageRefusedException(409, $"“{package.Id}” is a kind CoWork has built in; give the package another id.");
        if (packages.Find(package.Id) is { } have)
            throw new ConnectionPackageRefusedException(409, $"{have.Name} {have.Package.Version} is installed already. Remove it first to install another version.");
        return package;
    }

    /// <summary>Installs a package: ConnectionPackageInstalled records its connection.json and icon as they are. A package with its own
    /// connection service gets a one-time code for it, returned here and only here.</summary>
    public (ConnectionPackage Package, string? Code) Install(IReadOnlyDictionary<string, byte[]> files, long by)
    {
        var package = Check(files);
        var code = package.Service ? Tokens.NewCode() : null;
        store.Append(ctx =>
        {
            if (ctx.Scalar<string?>("SELECT status FROM connection_packages WHERE id=@id", new { id = package.Id }) == "installed")
                throw new ConnectionPackageRefusedException(409, $"{package.Title} is installed already. Remove it first to install another version.");
            var installed = new NewEvent(Stream(package.Id), "ConnectionPackageInstalled", new
            {
                packageId = package.Id, version = package.Version, title = package.Title, publisher = package.Publisher,
                manifest = JsonNode.Parse(files["connection.json"]), icon = package.Icon,
            }, by);
            if (code is null) return [installed];
            ctx.Execute("DELETE FROM connection_service_secrets WHERE package_id=@id", new { id = package.Id });     // a token from an earlier install stops working
            return [installed, ConnectionServices.IssueCode(ctx, package.Id, package.ServiceName, code, by)];
        });
        return (package, code);
    }

    /// <summary>A new one-time code for an installed service package's service (the last one expired, or the service moves).</summary>
    public string NewCode(string packageId, long by)
    {
        if (packages.Find(packageId) is not { Package: { Service: true } package })
            throw new ConnectionPackageRefusedException(404, "There's no package with a connection service installed with that id.");
        var code = Tokens.NewCode();
        store.Append(ctx =>
        {
            if (ctx.Scalar<string?>("SELECT status FROM connection_packages WHERE id=@packageId", new { packageId }) != "installed")
                throw new ConnectionPackageRefusedException(404, "There's no package with a connection service installed with that id.");
            return [ConnectionServices.IssueCode(ctx, packageId, package.ServiceName, code, by)];
        });
        return code;
    }

    /// <summary>Removes an installed package, unless a live connection uses its kind: disconnect it first.</summary>
    public void Remove(string packageId, long by)
    {
        if (packages.ShipsWithCoWork(packageId))
            throw new ConnectionPackageRefusedException(409, $"{packages.Find(packageId)!.Name} ships with CoWork, so it stays.");
        store.Append(ctx =>
        {
            if (ctx.Scalar<string?>("SELECT status FROM connection_packages WHERE id=@packageId", new { packageId }) != "installed")
                throw new ConnectionPackageRefusedException(404, "There's no connection package with that id installed.");
            var live = ctx.Query<string>("SELECT account FROM connections WHERE kind=@packageId AND removed_at IS NULL ORDER BY id", new { packageId }).ToList();
            if (live.Count > 0)
            {
                var title = ctx.Scalar<string>("SELECT title FROM connection_packages WHERE id=@packageId", new { packageId });
                throw new ConnectionPackageRefusedException(409, $"{title} is still connected ({string.Join(", ", live)}). Disconnect it first, in Connections.");
            }
            ctx.Execute("DELETE FROM connection_service_secrets WHERE package_id=@packageId", new { packageId });          // its service's token stops working
            return [new NewEvent(Stream(packageId), "ConnectionPackageRemoved", new { packageId }, by)];
        });
    }
}
