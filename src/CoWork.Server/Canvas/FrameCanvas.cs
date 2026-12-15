using System.Collections.Frozen;
using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// A frame kind: a canvas package's own page draws it, in the artifact sandbox, from its state. No package code runs on the server: CoWork only
/// checks a canvas's input and state against the JSON schemas its <c>canvas.json</c> declares (<see cref="CanvasSchema"/>), and reads its state
/// out to an agent as it is. It has no actions: a frame kind changes its state instead.
/// </summary>
public sealed class FrameCanvas(CanvasKindDeclaration declaration) : ICanvasKind
{
    public CanvasKindDeclaration Declaration { get; } = declaration;

    public CanvasCheck CheckInput(JsonNode? input) =>
        CanvasSchema.Check(Declaration.InputSchema, input) is { } why ? CanvasCheck.Refused($"That isn't what a {Declaration.Label.ToLowerInvariant()} opens with: {why}.") : CanvasCheck.Fine;

    public CanvasCheck CheckState(JsonNode? state) =>
        Declaration.Shared
            ? state is null ? CanvasCheck.Fine : CanvasCheck.Refused($"A {Declaration.Label.ToLowerInvariant()}'s state is shared: people change it together in its page, not by a state you give.")
            : CanvasSchema.Check(Declaration.StateSchema, state) is { } why ? CanvasCheck.Refused($"That isn't a state a {Declaration.Label.ToLowerInvariant()} can have: {why}.") : CanvasCheck.Fine;

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"A {Declaration.Label.ToLowerInvariant()} has no actions: change its state with cowork_canvas_write instead."));

    public string Read(CanvasReading canvas) => Declaration.Shared
        ? $"title: {canvas.Title}\ninput: {canvas.Input?.ToJsonString() ?? "{}"}\nIts state is shared: people change it together in its page, and it isn't read out to agents."
        : $"title: {canvas.Title}\ninput: {canvas.Input?.ToJsonString() ?? "{}"}\nstate: {canvas.State?.ToJsonString() ?? "null"}";
}

/// <summary>One canvas package: its <c>canvas.json</c> read into a kind's declaration, and its files by path.</summary>
public sealed record CanvasPackage(CanvasPackageRef Ref, CanvasKindDeclaration Kind, FrozenDictionary<string, byte[]> Files)
{
    /// <summary>The same package, removed by an admin: its kind is off everywhere, and its canvases still draw, read-only.</summary>
    public CanvasPackage AsRemoved()
    {
        var r = Ref with { Removed = true };
        return this with { Ref = r, Kind = Kind with { Package = r } };
    }

    /// <summary>Its icon as a data address (an SVG in an img can't run scripts), or null when it has none.</summary>
    public string? IconData =>
        Kind.Icon is { } path && Files.TryGetValue(path, out var svg) ? "data:image/svg+xml;base64," + Convert.ToBase64String(svg) : null;
}

/// <summary>A <c>canvas.json</c> CoWork can't take, with every reason.</summary>
public sealed class CanvasManifestException(string package, IReadOnlyList<string> problems)
    : Exception($"The canvas package {package} can't be used: {string.Join("; ", problems)}.")
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// Reads a canvas package's <c>canvas.json</c> (mockups/cowork/canvas-plan.html, section 05): one kind, with its id, version, title, a
/// description written for agents (and an optional one-line summary for people, a publisher and an SVG icon), its input schema and key, its
/// state schema (inline or a file in the package, with its size limit and the state it starts with), its view, and what it reads from the
/// thread. Everything is checked when it's read, so a kind in the registry is a kind CoWork can check.
/// </summary>
public static class CanvasManifest
{
    /// <summary>What a package may say it reads from the thread.</summary>
    public static readonly IReadOnlyList<string> Readable = ["artifacts"];
    public const int MostIconBytes = 16 * 1024;
    public const int MostActions = 20;

    public static CanvasPackage Read(JsonNode? manifest, IReadOnlyDictionary<string, byte[]> files, bool shipsWithCoWork)
    {
        var problems = new List<string>();
        var m = manifest as JsonObject;
        if (manifest is not null && m is null) problems.Add("canvas.json is a JSON object");
        string? Str(string key) => m?[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
        var id = Str("id");
        if (id is null || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z][a-z0-9-]{1,39}$")) problems.Add("\"id\" is a short name in lower case, like plan");
        var version = Str("version") ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+$")) problems.Add("\"version\" is like 1.0.0");
        var title = Str("title");
        if (title is null) problems.Add("\"title\" names the kind for people, like Plan");
        else if (title.Length > 40) problems.Add("\"title\" is at most 40 characters");
        var description = Str("description");
        if (description is null) problems.Add("\"description\" says what the kind is for, for agents");
        var summary = Str("summary");
        if (summary is { Length: > 120 }) problems.Add("\"summary\" is one line for people, at most 120 characters");
        var publisher = Str("publisher");
        if (publisher is { Length: > 60 }) problems.Add("\"publisher\" is at most 60 characters");

        JsonNode? FileOrInline(JsonNode? node, string what)
        {
            if (node is JsonObject o && o["$ref"] is JsonValue r && r.TryGetValue<string>(out var path) && path.StartsWith("./"))
            {
                if (!files.TryGetValue(path[2..], out var bytes)) { problems.Add($"{what} names {path}, which isn't in the package"); return null; }
                try { return JsonNode.Parse(bytes); } catch { problems.Add($"{path} isn't JSON"); return null; }
            }
            return node;
        }

        var input = FileOrInline(m?["input"], "\"input\"") as JsonObject;
        if (input is null) problems.Add("\"input\" is the JSON schema of what a canvas opens with");
        else foreach (var p in CanvasSchema.Unsupported(input)) problems.Add($"\"input\": {p}");
        var key = Str("key");
        if (key is not null && !key.StartsWith('/')) problems.Add("\"key\" is a JSON Pointer into the input, like /name");

        var stateDecl = m?["state"] as JsonObject;
        JsonObject? state = null; JsonNode? initial = null; var maxBytes = CanvasKindDeclaration.DefaultMaxStateBytes;
        // shared state (writing together, decision 9): a Yjs document its page keeps through the canvas SDK, merged and relayed by CoWork, with
        // no schema (a CRDT merges every change) and nothing to start from
        var shared = stateDecl?["shared"] is JsonValue sh && sh.TryGetValue<bool>(out var isShared) && isShared;
        if (stateDecl is null) problems.Add("\"state\" declares the canvas's state: { \"$ref\": \"./state.schema.json\", \"maxBytes\": …, \"initial\": … }, or { \"shared\": true }");
        else if (shared)
        {
            if (stateDecl["$ref"] is not null || stateDecl["schema"] is not null || stateDecl["initial"] is not null)
                problems.Add("a shared state has no schema and no initial state: CoWork merges everyone's changes to it (a Yjs document); say only { \"shared\": true }");
        }
        else
        {
            state = (stateDecl["$ref"] is not null ? FileOrInline(new JsonObject { ["$ref"] = stateDecl["$ref"]!.DeepClone() }, "\"state\"") : stateDecl["schema"]?.DeepClone()) as JsonObject;
            if (state is null) problems.Add("\"state\" names its schema with \"$ref\" (a file in the package) or gives it as \"schema\"");
            else foreach (var p in CanvasSchema.Unsupported(state)) problems.Add($"\"state\": {p}");
            if (stateDecl["maxBytes"] is JsonValue mb && mb.TryGetValue<int>(out var declared))
            {
                if (declared <= 0 || declared > CanvasKindDeclaration.MostStateBytes) problems.Add($"\"state.maxBytes\" is at most {CanvasKindDeclaration.MostStateBytes}");
                else maxBytes = declared;
            }
            initial = stateDecl["initial"]?.DeepClone();
            if (state is not null && CanvasSchema.Check(state, initial) is { } why) problems.Add($"\"state.initial\" doesn't match the state schema: {why}");
        }

        string? frame = null;
        if (m?["view"] is JsonObject view && view["frame"] is JsonValue f && f.TryGetValue<string>(out var fp))
        {
            if (!fp.StartsWith("./") || !files.ContainsKey(fp[2..])) problems.Add($"\"view.frame\" names {fp}, which isn't in the package");
            else frame = fp[2..];
        }
        else problems.Add("\"view\" says how it's drawn: { \"frame\": \"./index.html\" }, and \"service\": true for a kind its own process serves");
        // a service kind: the package's own process gives its state and carries out its actions (the canvas protocol); its frame draws it
        var service = m?["view"] is JsonObject sv && sv["service"] is JsonNode sn
            && (sn is JsonValue snv && snv.TryGetValue<bool>(out var on) ? on : Problem("\"view.service\" is true or false"));
        bool Problem(string p) { problems.Add(p); return false; }
        if (service && shared) problems.Add("a service kind's state is its service's to give: it can't be shared");
        var actions = new List<CanvasActionDeclaration>();
        if (m?["actions"] is JsonNode an)
        {
            if (an is not JsonArray aa) problems.Add("\"actions\" is a list of { \"name\", \"description\", \"input\", \"asks\" }");
            else if (aa.Count > 0 && !service) problems.Add("a frame kind has no actions: it changes its state instead. A service kind (\"view\": { \"service\": true }) has them");
            else if (aa.Count > MostActions) problems.Add($"a kind has at most {MostActions} actions");
            else foreach (var (a, i) in aa.Select((a, i) => (a, i)))
            {
                var o = a as JsonObject;
                string? Field(string key) => o?[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
                var name = Field("name");
                if (name is null || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]{0,39}$")) { problems.Add($"actions[{i}]: \"name\" is a short name in lower case, like merge"); continue; }
                if (actions.Any(x => x.Name == name)) { problems.Add($"actions[{i}]: there's another action called {name}"); continue; }
                var said = Field("description");
                if (said is null) problems.Add($"actions[{i}] ({name}): \"description\" says what it does, for agents and for whoever answers its ask");
                var schema = FileOrInline(o?["input"], $"actions[{i}].input") as JsonObject ?? (o?["input"] is null ? new JsonObject { ["type"] = "object" } : null);
                if (schema is null) problems.Add($"actions[{i}] ({name}): \"input\" is the JSON schema of what it takes");
                else foreach (var p in CanvasSchema.Unsupported(schema)) problems.Add($"actions[{i}] ({name}).input: {p}");
                var asks = o?["asks"] is JsonValue av && av.TryGetValue<bool>(out var ab) && ab;
                if (said is not null && schema is not null) actions.Add(new CanvasActionDeclaration(name, said, schema, asks));
            }
        }

        string? icon = null;
        if (Str("icon") is { } ip)
        {
            if (!ip.StartsWith("./") || !ip.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || !files.TryGetValue(ip[2..], out var svg)) problems.Add($"\"icon\" names an SVG in the package, like ./icon.svg");
            else if (svg.Length > MostIconBytes) problems.Add($"\"icon\" is at most {MostIconBytes / 1024} KB");
            else icon = ip[2..];
        }

        var reads = new List<string>();
        if (m?["reads"] is JsonNode rn)
        {
            if (rn is not JsonArray ra || ra.Any(x => x is not JsonValue xv || !xv.TryGetValue<string>(out _))) problems.Add("\"reads\" is a list, like [\"artifacts\"]");
            else foreach (var r in ra.Select(x => (string)x!).Distinct())
                if (Readable.Contains(r)) reads.Add(r); else problems.Add($"\"reads\" can name {string.Join(", ", Readable)}, not {r}");
        }

        // fileTypes: the file extensions it's the viewer for in an artifact canvas; it's handed the file it shows, so it reads artifacts
        var extensions = new List<string>();
        if (m?["fileTypes"] is JsonNode fn)
        {
            if (fn is not JsonArray fa || fa.Any(x => x is not JsonValue xv || !xv.TryGetValue<string>(out _))) problems.Add("\"fileTypes\" is a list of file extensions, like [\".mmd\"]");
            else foreach (var t in fa.Select(x => ((string)x!).ToLowerInvariant()).Distinct())
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(t, @"^\.[a-z0-9]{1,12}$")) problems.Add($"\"fileTypes\": {t} isn't a file extension, like .mmd");
                else if (ArtifactCanvas.ViewerFor("x" + t) != ArtifactCanvas.File) problems.Add($"\"fileTypes\": CoWork shows {t} files itself");
                else extensions.Add(t);
            }
            if (extensions.Count > 0 && !reads.Contains("artifacts")) problems.Add("a package with \"fileTypes\" is handed the artifacts it shows: say \"reads\": [\"artifacts\"]");
        }

        if (problems.Count > 0) throw new CanvasManifestException(id ?? "(no id)", problems);
        var package = new CanvasPackageRef(id!, version, shipsWithCoWork, publisher, reads);
        IReadOnlyList<ViewerDeclaration> viewers = extensions.Count > 0 ? [new ViewerDeclaration(id!, title!.ToLowerInvariant(), extensions)] : [];
        var kind = new CanvasKindDeclaration(id!, title!, description!, service ? CanvasKindDeclaration.ServiceDrawn : CanvasKindDeclaration.FrameDrawn,
            input!, state, actions, viewers, key, initial, maxBytes, package, frame, summary, icon, Shared: shared);
        return new CanvasPackage(package, kind, files.ToFrozenDictionary(StringComparer.Ordinal));
    }
}

/// <summary>
/// The canvas packages this server has, and their kinds as frame kinds in the canvas registry: the ones that ship with CoWork (Plan, Diagram),
/// embedded in the server from <c>Canvas/Packages/&lt;id&gt;/</c>, and the ones an admin installed. Installed packages are the Canvas packages
/// view (<c>canvas_packages</c>, <c>canvas_package_files</c>, built from CanvasPackageInstalled and CanvasPackageRemoved), their files in the
/// artifact store by their SHA-256; this keeps them read and checked in memory, and reads the view again after each commit that changes it
/// (in the write lock, so the next command already sees it). A removed package stays here, so its canvases still draw, read-only.
/// </summary>
public sealed class CanvasPackages : IDisposable
{
    const string Prefix = "CoWork.Server.CanvasPackages/";
    static readonly string[] Changes = ["CanvasPackageInstalled", "CanvasPackageRemoved"];
    private readonly Db? _db;
    private readonly ArtifactStore? _files;
    private readonly IDisposable? _sub;
    private volatile IReadOnlyList<CanvasPackage> _installed = [];
    private volatile IReadOnlyDictionary<string, ICanvasKind> _kinds = new Dictionary<string, ICanvasKind>();
    private readonly Dictionary<string, CanvasPackage> _read = new(StringComparer.Ordinal);    // each install read once, by its id and position

    /// <summary>The packages that ship with CoWork, always installed.</summary>
    public IReadOnlyList<CanvasPackage> Shipped { get; }
    /// <summary>Every package: the ones that ship with CoWork, then the installed ones (removed ones too).</summary>
    public IReadOnlyList<CanvasPackage> All => [.. Shipped, .. _installed];
    public IEnumerable<ICanvasKind> Kinds => _kinds.Values;

    public CanvasPackages(IEnumerable<CanvasPackage> shipped) { Shipped = shipped.ToList(); Rebuild(); }

    public CanvasPackages(IEnumerable<CanvasPackage> shipped, Db db, ArtifactStore files, IEventStore store) : this(shipped)
    {
        _db = db; _files = files;
        Reload();
        _sub = store.Subscribe(events => { if (events.Any(e => Changes.Contains(e.Type))) Reload(); });
    }

    public CanvasPackage? Find(string id) => All.FirstOrDefault(p => p.Ref.Id == id);
    public ICanvasKind? KindOf(string id) => _kinds.GetValueOrDefault(id);
    public bool ShipsWithCoWork(string id) => Shipped.Any(p => p.Ref.Id == id);

    sealed class Row
    {
        public string Id { get; set; } = ""; public string Manifest { get; set; } = ""; public string Status { get; set; } = ""; public long Position { get; set; }
    }
    sealed class FileRow { public string PackageId { get; set; } = ""; public string Path { get; set; } = ""; public string Sha256 { get; set; } = ""; }

    /// <summary>Reads the Canvas packages view again.</summary>
    public void Reload()
    {
        if (_db is null || _files is null) return;
        lock (_read)
        {
            using var c = _db.Open();
            var (rows, files) = Db.Snapshot(c, () => (
                Dapper.SqlMapper.Query<Row>(c, "SELECT id AS Id, manifest AS Manifest, status AS Status, position AS Position FROM canvas_packages ORDER BY id").ToList(),
                Dapper.SqlMapper.Query<FileRow>(c, "SELECT package_id AS PackageId, path AS Path, sha256 AS Sha256 FROM canvas_package_files").ToLookup(f => f.PackageId)));
            var list = new List<CanvasPackage>();
            foreach (var r in rows)
            {
                var key = $"{r.Id}@{r.Position}";
                if (!_read.TryGetValue(key, out var p))
                {
                    try
                    {
                        var bytes = files[r.Id].ToDictionary(f => f.Path, f => File.ReadAllBytes(_files.PathOf(f.Sha256)), StringComparer.Ordinal);
                        p = CanvasManifest.Read(JsonNode.Parse(r.Manifest), bytes, shipsWithCoWork: false);
                    }
                    catch (Exception e) when (e is IOException or CanvasManifestException or System.Text.Json.JsonException) { continue; }  // its files are gone: it can't draw
                    _read[key] = p;
                }
                list.Add(r.Status == "removed" ? p.AsRemoved() : p);
            }
            _installed = list;
            Rebuild();
        }
    }

    void Rebuild() => _kinds = All.GroupBy(p => p.Ref.Id).ToDictionary(g => g.Key,
        g => g.First().Kind.Drawn == CanvasKindDeclaration.ServiceDrawn ? (ICanvasKind)new ServiceCanvas(g.First().Kind) : new FrameCanvas(g.First().Kind));

    public void Dispose() => _sub?.Dispose();

    /// <summary>The packages that ship with CoWork, read and checked from the server's own files.</summary>
    public static IReadOnlyList<CanvasPackage> ReadShipped()
    {
        var asm = typeof(CanvasPackages).Assembly;
        var byPackage = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            var rest = name[Prefix.Length..].Replace('\\', '/');
            var slash = rest.IndexOf('/');
            if (slash <= 0) continue;
            using var s = asm.GetManifestResourceStream(name)!; using var ms = new MemoryStream(); s.CopyTo(ms);
            (byPackage.TryGetValue(rest[..slash], out var files) ? files : byPackage[rest[..slash]] = new(StringComparer.Ordinal))[rest[(slash + 1)..]] = ms.ToArray();
        }
        return byPackage.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
            CanvasManifest.Read(p.Value.TryGetValue("canvas.json", out var json) ? JsonNode.Parse(Encoding.UTF8.GetString(json)) : null, p.Value, shipsWithCoWork: true)).ToList();
    }

    /// <summary>Only the packages that ship with CoWork (for tests and tools that have no database).</summary>
    public static CanvasPackages ShippedWithCoWork() => new(ReadShipped());
}
