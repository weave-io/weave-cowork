using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One named version of a document: its number (1, 2, … in the document), its name, who named it and when, and, for an artifact's
/// document, the artifact's version it was saved as.</summary>
public sealed class NamedVersionRow
{
    public long CanvasId { get; set; } public int Number { get; set; } public string Name { get; set; } = ""; public string Text { get; set; } = "";
    public long ById { get; set; } public long At { get; set; } public int? ArtifactVersion { get; set; }
    /// <summary>The canvas's stream version it was named at: the version it names.</summary>
    public int Version { get; set; }
}

/// <summary>
/// Name version (writing together, slice 1): a version of a document someone can go back to and link in the thread. It records the document's
/// text as it is now, everything typed so far included (DocumentVersionNamed, in canvas-{id}: Markdown for rich text, or the code). For a
/// document from an artifact, naming a version is saving it: the same append publishes the artifact's next version, by the person who named it.
/// Anyone who sees the thread may name a version of an open document (the API checks that they see it).
/// A whiteboard's version is named the same way (whiteboard slice 3, decision 8), with an event of its own, WhiteboardVersionNamed, which
/// records the board as its lines (<see cref="BoardLines"/>): what search and the library read of a document's text doesn't apply to it, and the
/// board itself, picture and all, is read back from its shared state at the version it names.
/// </summary>
public sealed class DocumentVersions(IEventStore store, Db db, SharedDocuments docs, DocumentArtifacts artifacts)
{
    public const int MaxName = 80;

    /// <summary>A named version: its number and name, the artifact version it was saved as, and the canvas's stream version it names.</summary>
    public sealed record Named(int Number, string Name, int? ArtifactVersion, int Version = 0);

    public async Task<Named> Name(long canvasId, long person, string? name, CancellationToken ct = default)
    {
        var words = System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\s+", " ").Trim();
        if (words.Length == 0) throw new CanvasRefusedException(400, "A version needs a name, like \"Ready for review\".");
        if (words.Length > MaxName) throw new CanvasRefusedException(400, $"A version's name is at most {MaxName} characters.");
        // the edits it holds are recorded first, so the version it names comes after every one of them (Canvas history)
        docs.FlushDocument(canvasId);
        byte[] state;
        try { state = docs.Open(canvasId).State; }
        catch (EditRefusedException e) { throw new CanvasRefusedException(e.Status, e.Message); }
        CanvasRow row;
        using (var c = db.Open())
        {
            row = Canvases.Find(c, canvasId) ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
            if (Canvases.ArchivedRefusal(c, row) is { } archived) throw new CanvasRefusedException(409, archived);
        }
        if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so it can't have a new version.");
        if (row.Kind == WhiteboardCanvas.Id) return Board(row, person, words, state);
        var input = JsonNode.Parse(row.Input);
        var text = DocumentCanvas.Format(input) == "code" ? DocumentText.Code(state) : DocumentText.Markdown(state);
        var artifactId = (string?)input?["source"]?["kind"] == "artifact" ? (long?)input!["source"]!["artifact"] : null;
        (string Sha, long Size)? file = artifactId is null ? null : await artifacts.Store(text, ct);
        try
        {
            Named? named = null;
            var stored = store.Append(ctx =>
            {
                var number = ctx.Scalar<int>("SELECT COALESCE(MAX(number), 0) FROM document_versions WHERE canvas_id=@canvasId", new { canvasId }) + 1;
                var events = new List<NewEvent>();
                int? artifactVersion = null;
                if (artifactId is { } a)
                {
                    var (published, v) = DocumentArtifacts.NextVersion(ctx, a, person, file!.Value.Sha, file.Value.Size);
                    events.Add(published);
                    artifactVersion = v;
                }
                events.Add(new NewEvent(Canvases.Stream(canvasId), "DocumentVersionNamed", new
                {
                    canvasId, threadId = row.ThreadId, channelId = row.ChannelId, number, name = words, text, artifactId, artifactVersion,
                }, person));
                named = new(number, words, artifactVersion);
                return events;
            });
            return named! with { Version = stored.Single(e => e.Type == "DocumentVersionNamed").Version };
        }
        finally { if (file is { } f) artifacts.Release(f.Sha); }
    }

    /// <summary>A whiteboard's named version: its lines as they are now (WhiteboardVersionNamed, in canvas-{id}).</summary>
    Named Board(CanvasRow row, long person, string words, byte[] state)
    {
        string lines;
        using (var c = db.Open())
            lines = BoardLines.Print(WhiteboardLayout.Read(state), m => Q.Member(c, m) is { } x ? (x.Kind == "agent" ? x.Handle : x.DisplayName.Split(' ')[0]) : null);
        Named? named = null;
        var stored = store.Append(ctx =>
        {
            var number = ctx.Scalar<int>("SELECT COALESCE(MAX(number), 0) FROM document_versions WHERE canvas_id=@id", new { id = row.Id }) + 1;
            named = new(number, words, null);
            return [new NewEvent(Canvases.Stream(row.Id), "WhiteboardVersionNamed", new
            {
                canvasId = row.Id, threadId = row.ThreadId, channelId = row.ChannelId, number, name = words, text = lines,
            }, person)];
        });
        return named! with { Version = stored.Single().Version };
    }

    public static IReadOnlyList<NamedVersionRow> Of(SqliteConnection c, long canvasId) =>
        c.Query<NamedVersionRow>("SELECT canvas_id AS CanvasId, number, name, text, by_id AS ById, at, artifact_version AS ArtifactVersion, COALESCE(version, 0) AS Version FROM document_versions WHERE canvas_id=@canvasId ORDER BY number",
            new { canvasId }).ToList();
}
