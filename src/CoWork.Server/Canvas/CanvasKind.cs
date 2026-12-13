using System.Text.Json.Nodes;

namespace CoWork.Server;

// The canvas registry (docs/architecture/model/contexts/artifacts.c4): every canvas kind is a declaration, drawn one of three ways (built-in,
// frame or service), behind one interface, ICanvasKind, which the canvas commands ask about a kind. It holds no state. Built in: Artifact
// (ArtifactCanvas). Frame kinds come from canvas packages (FrameCanvas, CanvasPackages: Plan ships with CoWork); service kinds come with the
// canvas protocol (slice 5 of proposals/pluggable-canvas.c4).

/// <summary>How one file type shows in an artifact canvas: its id (the artifact's stored <c>kind</c>: html, markdown, …), what it is in
/// words ("page") and the file extensions it takes.</summary>
public sealed record ViewerDeclaration(string Id, string Words, IReadOnlyList<string> Extensions);

/// <summary>A named thing a kind does, with the schema its input is checked against. One declared with <see cref="Asks"/> becomes an ask.</summary>
public sealed record CanvasActionDeclaration(string Name, string Description, JsonObject InputSchema, bool Asks);

/// <summary>The canvas package a kind comes from: its id and version, and whether it ships with CoWork.</summary>
public sealed record CanvasPackageRef(string Id, string Version, bool ShipsWithCoWork);

/// <summary>What a canvas kind is: what <c>canvas.json</c> declares for a package's kinds, and what a built-in kind declares in code.</summary>
/// <param name="Drawn">"built-in", "frame" or "service".</param>
/// <param name="Key">A JSON Pointer into the input that gives a canvas its identity in a thread: the same key in the same thread is the same
/// canvas, so opening it again finds it rather than making a second one. Null: every open is a new canvas.</param>
/// <param name="InitialState">The state a canvas of this kind starts with when the opener gives none.</param>
/// <param name="MaxStateBytes">The most its state may weigh, as JSON.</param>
/// <param name="Frame">A frame kind's page, a path in its package.</param>
public sealed record CanvasKindDeclaration(
    string Id, string Label, string Description, string Drawn,
    JsonObject InputSchema, JsonObject? StateSchema,
    IReadOnlyList<CanvasActionDeclaration> Actions, IReadOnlyList<ViewerDeclaration> Viewers,
    string? Key = null, JsonNode? InitialState = null, int MaxStateBytes = CanvasKindDeclaration.DefaultMaxStateBytes,
    CanvasPackageRef? Package = null, string? Frame = null)
{
    public const string BuiltIn = "built-in";
    public const string FrameDrawn = "frame";
    public const int DefaultMaxStateBytes = 256 * 1024;
    /// <summary>The most any kind's state may weigh, whatever it declares.</summary>
    public const int MostStateBytes = 1024 * 1024;

    /// <summary>The canvas's key from its input (a string as it is, anything else as its JSON), or null when the kind has none or the input lacks it.</summary>
    public string? KeyOf(JsonNode? input) =>
        Key is null ? null : JsonPatch.Find(input, Key) switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            var n => n.ToJsonString(),
        };
}

/// <summary>A kind's answer to "is this valid?": fine, or refused with the reason, in words the caller sees.</summary>
public sealed record CanvasCheck(bool Ok, string? Why)
{
    public static readonly CanvasCheck Fine = new(true, null);
    public static CanvasCheck Refused(string why) => new(false, why);
}

/// <summary>An action to run on one canvas: by whom, and for whom when an agent acts for a person.</summary>
public sealed record CanvasAct(long CanvasId, string Action, JsonNode? Input, long By, long? OnBehalfOf);

/// <summary>What a kind answered for an action.</summary>
public sealed record CanvasOutcome(bool Ok, string Text);

/// <summary>One canvas as a kind reads it out to an agent: its title, its input, its state and its version.</summary>
public sealed record CanvasReading(string Title, JsonNode? Input, JsonNode? State, int Version);

/// <summary>One canvas kind, whichever way it's drawn: what the commands on a canvas ask about it.</summary>
public interface ICanvasKind
{
    CanvasKindDeclaration Declaration { get; }
    /// <summary>Is this what a canvas of this kind opens with?</summary>
    CanvasCheck CheckInput(JsonNode? input);
    /// <summary>Is this a state a canvas of this kind may have (after a change)?</summary>
    CanvasCheck CheckState(JsonNode? state);
    /// <summary>Runs a declared action. Only for built-in and service kinds.</summary>
    Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default);
    /// <summary>The canvas as text, for an agent.</summary>
    string Read(CanvasReading canvas);
}

/// <summary>Every canvas kind this server knows, by id: the built-in kinds, and the frame kinds of the canvas packages it has (slice 2: the
/// packages that ship with CoWork, <see cref="CanvasPackages"/>).</summary>
public sealed class CanvasRegistry
{
    private readonly IReadOnlyDictionary<string, ICanvasKind> _byId;
    public CanvasRegistry(IEnumerable<ICanvasKind> kinds, CanvasPackages? packages = null) =>
        _byId = kinds.Concat(packages?.Kinds ?? []).ToDictionary(k => k.Declaration.Id);
    public IEnumerable<ICanvasKind> All => _byId.Values;
    public ICanvasKind? Find(string id) => _byId.GetValueOrDefault(id);
}

/// <summary>
/// The Canvas kinds view: which kinds a project's threads may open, with their declarations. The built-in kinds, which every project has, and
/// the kinds of the canvas packages enabled in the project. Until packages are installed and enabled per project (slice 3: CanvasPackageInstalled,
/// CanvasPackageEnabled …, which change only <see cref="Enabled"/>), the packages that ship with CoWork are enabled in every project, and in
/// threads outside any project. A service kind is offline while its canvas service is (slice 5).
/// </summary>
public sealed class CanvasKinds(CanvasRegistry registry)
{
    public IReadOnlyList<CanvasKindDeclaration> For(long? projectId) =>
        registry.All.Select(k => k.Declaration).Where(d => Enabled(projectId, d)).OrderBy(d => d.Label, StringComparer.Ordinal).ToList();

    /// <summary>Whether a thread in the project may open a canvas of this kind.</summary>
    public bool Enabled(long? projectId, CanvasKindDeclaration kind) =>
        kind.Drawn == CanvasKindDeclaration.BuiltIn || kind.Package is { ShipsWithCoWork: true };
}
