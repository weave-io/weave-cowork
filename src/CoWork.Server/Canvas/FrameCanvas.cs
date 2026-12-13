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
        CanvasSchema.Check(Declaration.StateSchema, state) is { } why ? CanvasCheck.Refused($"That isn't a state a {Declaration.Label.ToLowerInvariant()} can have: {why}.") : CanvasCheck.Fine;

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"A {Declaration.Label.ToLowerInvariant()} has no actions: change its state with cowork_canvas_write instead."));

    public string Read(CanvasReading canvas) =>
        $"title: {canvas.Title}\ninput: {canvas.Input?.ToJsonString() ?? "{}"}\nstate: {canvas.State?.ToJsonString() ?? "null"}";
}

/// <summary>One canvas package: its <c>canvas.json</c> read into a kind's declaration, and its files by path.</summary>
public sealed record CanvasPackage(CanvasPackageRef Ref, CanvasKindDeclaration Kind, FrozenDictionary<string, byte[]> Files);

/// <summary>A <c>canvas.json</c> CoWork can't take, with every reason.</summary>
public sealed class CanvasManifestException(string package, IReadOnlyList<string> problems)
    : Exception($"The canvas package {package} can't be used: {string.Join("; ", problems)}.")
{
    public IReadOnlyList<string> Problems { get; } = problems;
}

/// <summary>
/// Reads a canvas package's <c>canvas.json</c> (mockups/cowork/canvas-plan.html, section 05): one kind, with its id, version, title, a
/// description written for agents, its input schema and key, its state schema (inline or a file in the package, with its size limit and the
/// state it starts with) and its view. Everything is checked when it's read, so a kind in the registry is a kind CoWork can check.
/// </summary>
public static class CanvasManifest
{
    public static CanvasPackage Read(JsonNode? manifest, IReadOnlyDictionary<string, byte[]> files, bool shipsWithCoWork)
    {
        var problems = new List<string>();
        var m = manifest as JsonObject;
        string? Str(string key) => m?[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
        var id = Str("id");
        if (id is null || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-z][a-z0-9-]{1,39}$")) problems.Add("\"id\" is a short name in lower case, like plan");
        var version = Str("version") ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+$")) problems.Add("\"version\" is like 1.0.0");
        var title = Str("title");
        if (title is null) problems.Add("\"title\" names the kind for people, like Plan");
        var description = Str("description");
        if (description is null) problems.Add("\"description\" says what the kind is for, for agents");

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
        if (stateDecl is null) problems.Add("\"state\" declares the canvas's state: { \"$ref\": \"./state.schema.json\", \"maxBytes\": …, \"initial\": … }");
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
        else problems.Add("\"view\" says how it's drawn: { \"frame\": \"./index.html\" }");
        if (m?["actions"] is JsonArray { Count: > 0 }) problems.Add("a frame kind has no actions: it changes its state instead");

        if (problems.Count > 0) throw new CanvasManifestException(id ?? "(no id)", problems);
        var package = new CanvasPackageRef(id!, version, shipsWithCoWork);
        var kind = new CanvasKindDeclaration(id!, title!, description!, CanvasKindDeclaration.FrameDrawn, input!, state, [], [],
            key, initial, maxBytes, package, frame);
        return new CanvasPackage(package, kind, files.ToFrozenDictionary(StringComparer.Ordinal));
    }
}

/// <summary>
/// The canvas packages this server has. Slice 2: the ones that ship with CoWork (Plan), embedded in the server from
/// <c>Canvas/Packages/&lt;id&gt;/</c>; installing and removing packages is slice 3. Their kinds join the canvas registry as frame kinds.
/// </summary>
public sealed class CanvasPackages
{
    const string Prefix = "CoWork.Server.CanvasPackages/";
    public IReadOnlyList<CanvasPackage> All { get; }
    public IEnumerable<ICanvasKind> Kinds => All.Select(p => new FrameCanvas(p.Kind));

    public CanvasPackages(IEnumerable<CanvasPackage> packages) => All = packages.ToList();

    public CanvasPackage? Find(string id) => All.FirstOrDefault(p => p.Ref.Id == id);

    /// <summary>The packages that ship with CoWork, read and checked from the server's own files.</summary>
    public static CanvasPackages ShippedWithCoWork()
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
        return new(byPackage.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p =>
            CanvasManifest.Read(p.Value.TryGetValue("canvas.json", out var json) ? JsonNode.Parse(Encoding.UTF8.GetString(json)) : null, p.Value, shipsWithCoWork: true)));
    }
}
