using System.Text.Json.Nodes;

namespace CoWork.Server;

// The canvas registry (docs/architecture/model/contexts/artifacts.c4): every canvas kind is a declaration, drawn one of three ways (built-in,
// frame or service), behind one interface, ICanvasKind, which the canvas commands ask about a kind. It holds no state. Built in: Artifact
// (ArtifactCanvas). Frame kinds come from canvas packages (FrameCanvas, CanvasPackages: Plan ships with CoWork); service kinds come with the
// canvas protocol (ServiceCanvas, in Canvas/CanvasServices.cs).

/// <summary>How one file type shows in an artifact canvas: its id (the artifact's stored <c>kind</c>: html, markdown, …), what it is in
/// words ("page") and the file extensions it takes.</summary>
public sealed record ViewerDeclaration(string Id, string Words, IReadOnlyList<string> Extensions);

/// <summary>A named thing a kind does, with the schema its input is checked against. One declared with <see cref="Asks"/> becomes an ask.</summary>
public sealed record CanvasActionDeclaration(string Name, string Description, JsonObject InputSchema, bool Asks);

/// <summary>The canvas package a kind comes from: its id and version, whether it ships with CoWork, who made it (<c>publisher</c>, for people),
/// what it may be handed from the thread (<c>reads</c>: nothing, or "artifacts"), and whether an admin removed it (its kinds then leave every
/// project, and canvases already open keep their last state, read-only).</summary>
public sealed record CanvasPackageRef(string Id, string Version, bool ShipsWithCoWork, string? Publisher = null, IReadOnlyList<string>? Reads = null, bool Removed = false)
{
    public IReadOnlyList<string> Reading => Reads ?? [];
}

/// <summary>What a canvas kind is: what <c>canvas.json</c> declares for a package's kinds, and what a built-in kind declares in code.</summary>
/// <param name="Drawn">"built-in", "frame" or "service".</param>
/// <param name="Key">A JSON Pointer into the input that gives a canvas its identity in a thread: the same key in the same thread is the same
/// canvas, so opening it again finds it rather than making a second one. Null: every open is a new canvas.</param>
/// <param name="InitialState">The state a canvas of this kind starts with when the opener gives none.</param>
/// <param name="MaxStateBytes">The most its state may weigh, as JSON.</param>
/// <param name="Frame">A frame kind's page, a path in its package.</param>
/// <param name="Summary">One line about it for people (project settings); <see cref="Description"/> is written for agents.</param>
/// <param name="Icon">A path in its package to an SVG icon, shown beside it in CoWork's screens.</param>
/// <param name="Shared">Its state is shared (writing together): a Yjs document that merges everyone's edits as they type, which the server relays
/// and records (Edit document, <see cref="SharedDocuments"/>), instead of a JSON state changed by a patch against a version. It has no state schema.</param>
public sealed record CanvasKindDeclaration(
    string Id, string Label, string Description, string Drawn,
    JsonObject InputSchema, JsonObject? StateSchema,
    IReadOnlyList<CanvasActionDeclaration> Actions, IReadOnlyList<ViewerDeclaration> Viewers,
    string? Key = null, JsonNode? InitialState = null, int MaxStateBytes = CanvasKindDeclaration.DefaultMaxStateBytes,
    CanvasPackageRef? Package = null, string? Frame = null, string? Summary = null, string? Icon = null, bool Shared = false)
{
    public const string BuiltIn = "built-in";
    public const string FrameDrawn = "frame";
    /// <summary>A package's own process serves it over the canvas protocol: it gives the state its frame draws and carries out its actions.</summary>
    public const string ServiceDrawn = "service";

    /// <summary>"a plan", "an issue": the kind's label in lower case, after a or an.</summary>
    public string ALabel => (Label.Length > 0 && "aeiouAEIOU".Contains(Label[0]) ? "an " : "a ") + Label.ToLowerInvariant();

    /// <summary>The canvas service of a service kind, as people see it: forge-service.</summary>
    public string? Service => Drawn == ServiceDrawn && Package is { } p ? CanvasServices.NameOf(p.Id) : null;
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

/// <summary>An action to run on one canvas: by whom, and for whom when an agent acts for a person; <see cref="ActionId"/> is its stream's id
/// (canvas-action-{id}), which a canvas service names in its answer.</summary>
public sealed record CanvasAct(long CanvasId, string Action, JsonNode? Input, long By, long? OnBehalfOf, long ActionId = 0);

/// <summary>What a kind answered for an action: <see cref="Text"/> is recorded (CanvasActed, CanvasActionFailed); <see cref="Detail"/> (what a page
/// says, say) and <see cref="Png"/> (a screenshot, base64) only go back to the agent waiting for it, and are never recorded.</summary>
public sealed record CanvasOutcome(bool Ok, string Text, string? Detail = null, string? Png = null);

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

/// <summary>Every canvas kind this server knows, by id: the built-in kinds, and the frame kinds of the canvas packages it has (<see cref="CanvasPackages"/>:
/// the ones that ship with CoWork, and the ones an admin installed, including removed ones, whose canvases still draw, read-only).</summary>
public sealed class CanvasRegistry
{
    private readonly IReadOnlyDictionary<string, ICanvasKind> _builtIn;
    private readonly CanvasPackages? _packages;
    public CanvasRegistry(IEnumerable<ICanvasKind> kinds, CanvasPackages? packages = null)
    {
        _builtIn = kinds.ToDictionary(k => k.Declaration.Id);
        _packages = packages;
    }
    public IEnumerable<ICanvasKind> All => _builtIn.Values.Concat(_packages?.Kinds ?? []);
    public ICanvasKind? Find(string id) => _builtIn.GetValueOrDefault(id) ?? _packages?.KindOf(id);
    /// <summary>Whether a package may take this id: no built-in kind has it.</summary>
    public bool IsBuiltIn(string id) => _builtIn.ContainsKey(id);
}

/// <summary>
/// The Canvas kinds view: which kinds a project's threads may open, with their declarations. It is built from the canvas packages' events in
/// Artifacts (CanvasPackageInstalled, CanvasPackageRemoved, in canvas-package-{id}: <see cref="CanvasPackages"/>) and a lead's choices in
/// Projects (CanvasPackageEnabled, CanvasPackageDisabled, in project-{id}: the <c>project_canvas_packages</c> table, <see cref="Choices"/>).
/// Every project has the built-in kinds. A package that ships with CoWork is on in every project until a lead turns it off; one an admin
/// installed is off until a lead turns it on. A removed package is off everywhere. A thread outside any project has the built-in kinds and the
/// packages that ship with CoWork. A service kind is offline while its canvas service is (slice 5).
/// </summary>
public sealed class CanvasKinds(CanvasRegistry registry)
{
    /// <summary>A project's choices, package by package (true: on); what a lead hasn't chosen isn't in it.</summary>
    public const string ChoicesSql = "SELECT package_id AS Package, enabled AS Enabled FROM project_canvas_packages WHERE project_id=@projectId";

    public sealed class Choice { public string Package { get; set; } = ""; public bool Enabled { get; set; } }

    public static IReadOnlyDictionary<string, bool> Choices(Microsoft.Data.Sqlite.SqliteConnection c, long? projectId) =>
        projectId is null ? new Dictionary<string, bool>() : Dapper.SqlMapper.Query<Choice>(c, ChoicesSql, new { projectId }).ToDictionary(x => x.Package, x => x.Enabled);

    public static IReadOnlyDictionary<string, bool> Choices(IDecisionContext ctx, long? projectId) =>
        projectId is null ? new Dictionary<string, bool>() : ctx.Query<Choice>(ChoicesSql, new { projectId }).ToDictionary(x => x.Package, x => x.Enabled);

    public IReadOnlyList<CanvasKindDeclaration> For(IReadOnlyDictionary<string, bool> choices) =>
        registry.All.Select(k => k.Declaration).Where(d => Enabled(d, choices)).OrderBy(d => d.Label, StringComparer.Ordinal).ToList();

    public IReadOnlyList<CanvasKindDeclaration> For(Microsoft.Data.Sqlite.SqliteConnection c, long? projectId) => For(Choices(c, projectId));

    /// <summary>Whether a thread in a project with these choices may open a canvas of this kind.</summary>
    public static bool Enabled(CanvasKindDeclaration kind, IReadOnlyDictionary<string, bool> choices) =>
        kind.Drawn == CanvasKindDeclaration.BuiltIn
        || kind.Package is { Removed: false } p && (choices.TryGetValue(p.Id, out var on) ? on : p.ShipsWithCoWork);
}
