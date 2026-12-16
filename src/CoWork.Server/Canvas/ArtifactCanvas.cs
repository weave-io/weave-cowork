using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The built-in Artifact kind: what an agent shows with <c>cowork_show</c>, one file (and the files beside it) in a version. It is built from
/// Artifacts' own events (ArtifactPublished, ArtifactRedacted), so it has no canvas state and no actions. Its viewers say how each file type
/// shows: the file's extension picks the viewer, and the viewer's id is the artifact's stored <c>kind</c> (html, markdown, …), which never changes.
/// </summary>
public sealed class ArtifactCanvas : ICanvasKind
{
    public const string Id = "artifact";

    /// <summary>The viewers, in the order they're matched; <see cref="File"/> takes anything else (it downloads).</summary>
    public static readonly IReadOnlyList<ViewerDeclaration> Viewers =
    [
        new("html", "page", [".html", ".htm"]),
        new("markdown", "document", [".md", ".markdown"]),
        new("image", "image", [".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif"]),
        new("svg", "image", [".svg"]),
        new("csv", "table", [".csv"]),
        new("json", "data", [".json"]),
        new("pdf", "PDF", [".pdf"]),
        // a Word file, read only (writing together, decision 7): drawn as a document; it's changed in Word, or opened as a document from its text
        new("word", "Word document", [".docx"]),
    ];
    public static readonly ViewerDeclaration File = new("file", "file", []);

    private static readonly IReadOnlyDictionary<string, ViewerDeclaration> ByExtension =
        Viewers.SelectMany(v => v.Extensions.Select(e => (e, v))).ToDictionary(x => x.e, x => x.v, StringComparer.OrdinalIgnoreCase);

    /// <summary>The viewer for a file, by its extension.</summary>
    public static ViewerDeclaration ViewerFor(string path) => ByExtension.GetValueOrDefault(Path.GetExtension(path), File);

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Artifact",
        "A file an agent wrote in its workspace and showed with cowork_show: a page, a document, an image, a table or a PDF, in versions.",
        CanvasKindDeclaration.BuiltIn,
        new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["path"] = new JsonObject { ["type"] = "string", ["description"] = "The file's path in the workspace." } },
            ["required"] = new JsonArray("path"),
        },
        StateSchema: null, Actions: [], Viewers: [.. Viewers, File],
        Summary: "Files agents show: pages, documents, images, tables, PDFs");

    public CanvasCheck CheckInput(JsonNode? input) =>
        input is JsonObject o && o["path"] is JsonValue v && v.TryGetValue<string>(out var path) && ArtifactKinds.SafePath(path)
            ? CanvasCheck.Fine
            : CanvasCheck.Refused("An artifact opens with the path of a file in the workspace, relative to it, like reports/tax-apis/index.html.");

    public CanvasCheck CheckState(JsonNode? state) =>
        state is null ? CanvasCheck.Fine : CanvasCheck.Refused("An artifact has no state to change: show the file again for its next version.");

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"An artifact has no actions, so it can't {act.Action}."));

    public string Read(CanvasReading canvas)
    {
        var path = (string?)canvas.Input?["path"] ?? "";
        var words = ViewerFor(path).Words;
        return $"\"{canvas.Title}\", {("aeiou".Contains(words[0]) ? "an" : "a")} {words} ({path}), version {canvas.Version}.";
    }
}
