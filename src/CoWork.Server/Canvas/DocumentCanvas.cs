using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>What a shared kind starts from: its whole first state (a Yjs update, empty to start empty), a title when the opener gave none (an
/// artifact's), the input as it's recorded when the kind fills something in (a document from an artifact: its format and language), and who
/// wrote that text when it isn't the opener (an artifact's: whoever published its version), for who wrote what.</summary>
public sealed record SharedSeed(byte[] State, string? Title = null, JsonObject? Input = null, long? WrittenBy = null);

/// <summary>A kind whose state is shared (<see cref="CanvasKindDeclaration.Shared"/>): Open canvas asks it what a new canvas starts from, which is
/// recorded as the canvas's first edit (DocumentEdited, by the opener) in the same transaction as CanvasOpened.</summary>
public interface ISharedCanvasKind : ICanvasKind
{
    /// <summary>The first state of a canvas opened with this input in this thread, or null when it starts empty. Refuses (a
    /// <see cref="CanvasRefusedException"/>) a source the thread can't read.</summary>
    SharedSeed? Seed(IDecisionContext ctx, long threadId, JsonNode? input);
}

/// <summary>
/// The built-in Document kind (writing together, slice 1): a document people and agents write in at the same time, rich text that reads and writes
/// Markdown, or code in its language. Its state is shared (a Yjs document: <see cref="DocumentText"/> says how it's laid out). Its input says its
/// format and its source, where it lives:
/// <list type="bullet">
/// <item><c>cowork</c>: a new document in CoWork, starting from <c>text</c> (Markdown, or the code) when it's given;</item>
/// <item><c>artifact</c>: an artifact's version (by default its latest) in the same thread, whose file it starts from; one document per artifact in
/// a thread (its key).</item>
/// </list>
/// </summary>
public sealed class DocumentCanvas(ArtifactStore blobs) : ISharedCanvasKind
{
    public const string Id = "document";
    /// <summary>The most text a document starts from, as an input's text or an artifact's file.</summary>
    public const int MaxSeedBytes = 1024 * 1024;

    static readonly JsonObject Schema = (JsonObject)JsonNode.Parse("""
    {
      "type": "object",
      "properties": {
        "format": { "enum": ["markdown", "code"], "description": "markdown: rich text that reads and writes Markdown; code: plain text in a language." },
        "language": { "type": "string", "maxLength": 40, "description": "For code: its language, like ts or python." },
        "source": {
          "type": "object",
          "description": "Where it lives: {\"kind\":\"cowork\"} for a new document, {\"kind\":\"artifact\",\"artifact\":<id>,\"version\":<n>} for an artifact's version (the latest when no version) in this thread.",
          "properties": {
            "kind": { "enum": ["cowork", "artifact"] },
            "artifact": { "type": "integer", "minimum": 1 },
            "version": { "type": "integer", "minimum": 1 }
          },
          "required": ["kind"]
        },
        "text": { "type": "string", "description": "A new document's first text: Markdown, or the code." }
      }
    }
    """)!;

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Document",
        "A document people and agents write in at the same time: rich text that reads and writes Markdown, or code. Open a new one with " +
        "{\"format\":\"markdown\",\"source\":{\"kind\":\"cowork\"},\"text\":\"# Title\\n…\"}, or an artifact's version with " +
        "{\"source\":{\"kind\":\"artifact\",\"artifact\":3}}. Everyone who sees the thread can open it and write in it.",
        CanvasKindDeclaration.BuiltIn, Schema, StateSchema: null, Actions: [], Viewers: [],
        Key: "/source/artifact", Summary: "Documents people and agents write in together", Shared: true);

    public CanvasCheck CheckInput(JsonNode? input)
    {
        if (input is not JsonObject o) return CanvasCheck.Refused("A document opens with its format and source, like {\"format\":\"markdown\",\"source\":{\"kind\":\"cowork\"}}.");
        if (o["format"] is { } f && (string?)f is not ("markdown" or "code")) return CanvasCheck.Refused("A document's format is markdown or code.");
        var source = o["source"] as JsonObject;
        switch ((string?)source?["kind"])
        {
            case null or "cowork": break;
            case "artifact" when source!["artifact"] is JsonValue a && a.TryGetValue<long>(out var id) && id > 0
                && (source["version"] is null || source["version"] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0): break;
            case "artifact": return CanvasCheck.Refused("An artifact's document names the artifact (its id) and, if not its latest, the version: {\"kind\":\"artifact\",\"artifact\":3,\"version\":2}.");
            default: return CanvasCheck.Refused("A document's source is cowork (a new document) or artifact (an artifact's version).");
        }
        if (o["text"] is { } t && t.GetValueKind() != System.Text.Json.JsonValueKind.String) return CanvasCheck.Refused("A document's text is a string: Markdown, or the code.");
        if (System.Text.Encoding.UTF8.GetByteCount((string?)o["text"] ?? "") > MaxSeedBytes) return CanvasCheck.Refused($"A document starts from at most {MaxSeedBytes / 1024} KB of text.");
        return CanvasCheck.Fine;
    }

    public CanvasCheck CheckState(JsonNode? state) =>
        state is null ? CanvasCheck.Fine : CanvasCheck.Refused("A document's state is shared: it changes by edits.");

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"A document has no actions, so it can't {act.Action}."));

    public string Read(CanvasReading canvas) => $"\"{canvas.Title}\", a document ({Format(canvas.Input)}), version {canvas.Version}.";

    /// <summary>markdown or code (a document from an artifact is code unless the artifact is Markdown).</summary>
    public static string Format(JsonNode? input) => (string?)input?["format"] ?? "markdown";

    public SharedSeed? Seed(IDecisionContext ctx, long threadId, JsonNode? input)
    {
        var source = input?["source"] as JsonObject;
        if ((string?)source?["kind"] != "artifact")
        {
            // the text it starts from is its first edit, not part of its input
            var without = input?.DeepClone() as JsonObject;
            without?.Remove("text");
            return (string?)input?["text"] is { Length: > 0 } text ? new(Format(input) == "code" ? DocumentText.FromCode(text) : DocumentText.FromMarkdown(text), null, without) : null;
        }
        var artifactId = (long)source!["artifact"]!;
        var version = (int?)source["version"];
        var v = ctx.Query<(int Version, string Title, string Kind, string Entry, int Redacted, long PublishedBy)>(
            @"SELECT v.version, v.title, v.kind, v.entry, v.redacted, v.published_by FROM artifact_versions v JOIN artifacts a ON a.id=v.artifact_id
              WHERE v.artifact_id=@artifactId AND a.thread_id=@threadId AND (@version IS NULL AND v.version=a.version OR v.version=@version)",
            new { artifactId, threadId, version }).FirstOrDefault();
        if (v.Version == 0) throw new CanvasRefusedException(400, version is null ? $"There's no artifact {artifactId} in this thread." : $"Artifact {artifactId} in this thread has no version {version}.");
        if (v.Redacted != 0) throw new CanvasRefusedException(400, $"\"{v.Title}\" v{v.Version} was redacted, so there's nothing to open.");
        var file = ctx.Query<(string Sha, long Size)>("SELECT sha256, size FROM artifact_files WHERE artifact_id=@artifactId AND version=@v AND path=@entry",
            new { artifactId, v = v.Version, entry = v.Entry }).FirstOrDefault();
        if (file.Sha is null || !blobs.Has(file.Sha)) throw new CanvasRefusedException(400, $"\"{v.Title}\" v{v.Version}'s file isn't on this server any more.");
        if (file.Size > MaxSeedBytes) throw new CanvasRefusedException(400, $"\"{v.Title}\" is {Artifacts.Size(file.Size)}; a document opens a file of at most {MaxSeedBytes / 1024} KB.");
        var content = File.ReadAllText(blobs.PathOf(file.Sha));
        var recorded = (JsonObject)input!.DeepClone();
        recorded["source"]!["version"] = v.Version;           // the version it was opened from, so saving can say what it's after
        recorded["format"] ??= v.Kind == "markdown" ? "markdown" : "code";
        if ((string?)recorded["format"] == "code") recorded["language"] ??= Path.GetExtension(v.Entry).TrimStart('.').ToLowerInvariant() is { Length: > 0 } ext ? ext : null;
        return new((string?)recorded["format"] == "code" ? DocumentText.FromCode(content) : DocumentText.FromMarkdown(content), v.Title, recorded, v.PublishedBy);
    }
}
