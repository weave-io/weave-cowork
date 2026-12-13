using System.Text.Json.Nodes;

namespace CoWork.Server;

// The canvas registry (docs/architecture/model/proposals/pluggable-canvas.c4, slice 1): every canvas kind is a declaration, drawn one of three
// ways (built-in, frame or service), behind one interface, ICanvasKind, which the canvas commands ask about a kind. It holds no state. Slice 1
// has one built-in kind, Artifact (ArtifactCanvas); frame kinds come with canvas packages (slice 3), service kinds with the canvas protocol (slice 5).

/// <summary>How one file type shows in an artifact canvas: its id (the artifact's stored <c>kind</c>: html, markdown, …), what it is in
/// words ("page") and the file extensions it takes.</summary>
public sealed record ViewerDeclaration(string Id, string Words, IReadOnlyList<string> Extensions);

/// <summary>A named thing a kind does, with the schema its input is checked against. One declared with <see cref="Asks"/> becomes an ask.</summary>
public sealed record CanvasActionDeclaration(string Name, string Description, JsonObject InputSchema, bool Asks);

/// <summary>What a canvas kind is: what <c>canvas.json</c> declares for a package's kinds, and what a built-in kind declares in code.</summary>
/// <param name="Drawn">"built-in", "frame" or "service".</param>
public sealed record CanvasKindDeclaration(
    string Id, string Label, string Description, string Drawn,
    JsonObject InputSchema, JsonObject? StateSchema,
    IReadOnlyList<CanvasActionDeclaration> Actions, IReadOnlyList<ViewerDeclaration> Viewers)
{
    public const string BuiltIn = "built-in";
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

/// <summary>Every canvas kind this server knows, by id. Slice 1: the built-in kinds.</summary>
public sealed class CanvasRegistry(IEnumerable<ICanvasKind> kinds)
{
    private readonly IReadOnlyDictionary<string, ICanvasKind> _byId = kinds.ToDictionary(k => k.Declaration.Id);
    public IEnumerable<ICanvasKind> All => _byId.Values;
    public ICanvasKind? Find(string id) => _byId.GetValueOrDefault(id);
}

/// <summary>
/// The Canvas kinds view: which kinds a project's threads may open, with their declarations. Slice 1 has only the built-in kinds, which every
/// project has; canvas packages installed and enabled per project come in slice 3 (CanvasPackageInstalled, CanvasPackageEnabled …), and a
/// service kind is offline while its canvas service is (slice 5).
/// </summary>
public sealed class CanvasKinds(CanvasRegistry registry)
{
    public IReadOnlyList<CanvasKindDeclaration> For(long? projectId) =>
        registry.All.Select(k => k.Declaration).Where(d => d.Drawn == CanvasKindDeclaration.BuiltIn).OrderBy(d => d.Label, StringComparer.Ordinal).ToList();
}
