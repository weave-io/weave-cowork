using System.IO.Compression;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>A canvas package command refused: nothing was recorded. <see cref="Problems"/> lists what's wrong with its canvas.json.</summary>
public sealed class CanvasPackageRefusedException(int status, string why, IReadOnlyList<string>? problems = null) : Exception(why)
{
    public int Status { get; } = status;
    public IReadOnlyList<string> Problems { get; } = problems ?? [];
}

/// <summary>
/// Install canvas package and Remove canvas package (docs/architecture/model/contexts/artifacts.c4, canvasPackages.installPackage): an admin's
/// commands, checked by the API. Installing reads a package's files (a .zip with <c>canvas.json</c> at its root or in its one folder), checks
/// its <c>canvas.json</c> (<see cref="CanvasManifest"/>), stores its files content-addressed in the artifact store and records
/// CanvasPackageInstalled in <c>canvas-package-{id}</c>. Removing records CanvasPackageRemoved: its kind leaves every project, and canvases
/// already open keep their last state, read-only. A package that ships with CoWork can't be installed over or removed; a lead turns it off.
/// A package whose kind is drawn by a canvas service gets a one-time code for its service with the install (CanvasServiceCodeIssued, in
/// canvas-service-{id}), and removing it revokes the service's token.
/// </summary>
public sealed class CanvasPackageCommands(IEventStore store, ArtifactStore blobs, CanvasPackages packages, CanvasRegistry registry, CanvasServices services)
{
    public const long MostZipBytes = 5 * 1024 * 1024, MostUnzippedBytes = 20 * 1024 * 1024;
    public const int MostFiles = 200;
    /// <summary>Kinds CoWork draws itself, now or soon (slice 4): no package may take their ids.</summary>
    public static readonly IReadOnlyList<string> Reserved = ["artifact", "changes", "preview"];

    public static string Stream(string packageId) => $"canvas-package-{packageId}";

    /// <summary>A package's files from its .zip, by path; a package in one folder loses the folder's name.</summary>
    public static IReadOnlyDictionary<string, byte[]> Unzip(Stream zip)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
            var entries = archive.Entries.Where(en => !en.FullName.EndsWith('/') && !en.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal)).ToList();
            if (entries.Count > MostFiles) throw new CanvasPackageRefusedException(400, $"A package has at most {MostFiles} files; this one has {entries.Count}.");
            long total = 0;
            foreach (var en in entries)
            {
                var path = en.FullName.Replace('\\', '/');
                if (!ArtifactKinds.SafePath(path)) throw new CanvasPackageRefusedException(400, $"“{path}” isn't a path a package can have.");
                using var s = en.Open(); using var ms = new MemoryStream();
                var buf = new byte[81920]; int n;
                while ((n = s.Read(buf)) > 0)
                {
                    total += n;
                    if (total > MostUnzippedBytes) throw new CanvasPackageRefusedException(400, $"A package unzips to at most {MostUnzippedBytes / 1024 / 1024} MB.");
                    ms.Write(buf, 0, n);
                }
                files[path] = ms.ToArray();
            }
        }
        catch (InvalidDataException) { throw new CanvasPackageRefusedException(400, "That isn't a .zip file."); }
        if (!files.ContainsKey("canvas.json"))
        {
            var tops = files.Keys.Select(p => p.Split('/')[0]).Distinct().ToList();
            if (tops.Count == 1 && files.ContainsKey($"{tops[0]}/canvas.json"))
                return files.ToDictionary(f => f.Key[(tops[0].Length + 1)..], f => f.Value, StringComparer.Ordinal);
            throw new CanvasPackageRefusedException(400, "There's no canvas.json at the package's root.");
        }
        return files;
    }

    /// <summary>What the package declares, checked as Install would check it; nothing is recorded.</summary>
    public CanvasPackage Check(IReadOnlyDictionary<string, byte[]> files)
    {
        JsonNode? manifest;
        try { manifest = JsonNode.Parse(files["canvas.json"]); }
        catch (System.Text.Json.JsonException e) { throw new CanvasPackageRefusedException(400, "canvas.json isn't JSON.", [e.Message]); }
        CanvasPackage package;
        try { package = CanvasManifest.Read(manifest, files, shipsWithCoWork: false); }
        catch (CanvasManifestException e) { throw new CanvasPackageRefusedException(400, "Its canvas.json can't be used.", e.Problems); }
        var id = package.Ref.Id;
        if (packages.ShipsWithCoWork(id)) throw new CanvasPackageRefusedException(409, $"{package.Kind.Label} ships with CoWork, so it's always installed: a lead turns it off per project.");
        if (registry.IsBuiltIn(id) || Reserved.Contains(id)) throw new CanvasPackageRefusedException(409, $"“{id}” is a kind CoWork draws itself; give the package another id.");
        if (packages.Find(id) is { Ref.Removed: false } have)
            throw new CanvasPackageRefusedException(409, $"{have.Kind.Label} {have.Ref.Version} is installed already. Remove it first to install another version.");
        if (package.Kind.Drawn == CanvasKindDeclaration.ServiceDrawn && !services.Enabled)
            throw new CanvasPackageRefusedException(400, $"{package.Kind.Label} comes with a canvas service, and this server doesn't take canvas services (COWORK_CANVAS_SERVICES is off).");
        return package;
    }

    /// <summary>Installs a package: its files go into the artifact store, and CanvasPackageInstalled records it. A service package's service
    /// gets a one-time code, returned here and only here.</summary>
    public async Task<(CanvasPackage Package, string? Code)> Install(IReadOnlyDictionary<string, byte[]> files, long by, CancellationToken ct = default)
    {
        var package = Check(files);
        var code = package.Kind.Drawn == CanvasKindDeclaration.ServiceDrawn ? Tokens.NewCode() : null;
        var stored = new List<(string Path, string Sha, long Size)>();
        try
        {
            foreach (var (path, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                using var ms = new MemoryStream(bytes, writable: false);
                var (sha, size) = await blobs.Save(ms, MostUnzippedBytes, ct);
                stored.Add((path, sha, size));
            }
            store.Append(ctx =>
            {
                if (ctx.Scalar<string?>("SELECT status FROM canvas_packages WHERE id=@id", new { id = package.Ref.Id }) == "installed")
                    throw new CanvasPackageRefusedException(409, $"{package.Kind.Label} is installed already. Remove it first to install another version.");
                var installed = new NewEvent(Stream(package.Ref.Id), "CanvasPackageInstalled", new
                {
                    packageId = package.Ref.Id, version = package.Ref.Version, title = package.Kind.Label, publisher = package.Ref.Publisher,
                    manifest = JsonNode.Parse(files["canvas.json"]),
                    files = stored.Select(f => new { path = f.Path, sha256 = f.Sha, size = f.Size }),
                }, by);
                if (code is null) return [installed];
                ctx.Execute("DELETE FROM canvas_service_secrets WHERE package_id=@id", new { id = package.Ref.Id });     // a token from an earlier install stops working
                return [installed, CanvasServices.IssueCode(ctx, package.Ref.Id, code, by)];
            });
        }
        finally { blobs.Unpin(stored.Select(f => f.Sha)); }
        return (package, code);
    }

    /// <summary>A new one-time code for an installed service package's service (the last one expired, or the service moves).</summary>
    public string NewCode(string packageId, long by)
    {
        var code = Tokens.NewCode();
        store.Append(ctx =>
        {
            if (ctx.Scalar<string?>("SELECT status FROM canvas_packages WHERE id=@packageId", new { packageId }) != "installed" || registry.Find(packageId) is not ServiceCanvas)
                throw new CanvasPackageRefusedException(404, "There's no package with a canvas service installed with that id.");
            return [CanvasServices.IssueCode(ctx, packageId, code, by)];
        });
        return code;
    }

    /// <summary>Removes an installed package: its kind leaves every project; canvases already open keep their last state, read-only.</summary>
    public void Remove(string packageId, long by)
    {
        if (packages.ShipsWithCoWork(packageId))
            throw new CanvasPackageRefusedException(409, $"{packages.Find(packageId)!.Kind.Label} ships with CoWork, so it stays: a lead turns it off per project.");
        store.Append(ctx =>
        {
            var status = ctx.Scalar<string?>("SELECT status FROM canvas_packages WHERE id=@packageId", new { packageId });
            if (status != "installed") throw new CanvasPackageRefusedException(404, "There's no canvas package with that id installed.");
            ctx.Execute("DELETE FROM canvas_service_secrets WHERE package_id=@packageId", new { packageId });          // its service's token stops working
            return [new NewEvent(Stream(packageId), "CanvasPackageRemoved", new { packageId }, by)];
        });
    }
}
