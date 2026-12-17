using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A canvas made from parts of a whiteboard in the same thread (Turn into a Diagram or a Plan, whiteboard slice 4): the board, the parts'
/// ids, and the section they are or are in, when there is one (what the canvas says it is "from").</summary>
public sealed record CanvasMadeFrom(long CanvasId, IReadOnlyList<string> Parts, string? Section);

/// <summary>
/// Turn into a Diagram or a Plan, on both sides (whiteboard slice 4, decision 6). Turn into itself is an ordinary Give work: a person's reply in the
/// thread mentioning an agent, quoting the board with the selected parts and what to make (<see cref="Dispatcher.Quote.TurnInto"/>). The agent
/// opens the new canvas with cowork_canvas_open and <c>from</c>, which <see cref="Resolve"/> checks against the board as it is now; CanvasOpened
/// keeps it, and the view Canvases made from (<c>canvases_made_from</c>) gives the new canvas where it came from (<see cref="Of"/>) and the board
/// what its parts turned into (<see cref="TurnedInto"/>). The board itself doesn't change.
/// </summary>
public static class MadeFrom
{
    /// <summary>What Turn into makes: a Diagram or a Plan, each a canvas kind of its own, and what its state holds (the kind's own description says more).</summary>
    public static readonly IReadOnlyDictionary<string, (string Words, string State)> Kinds = new Dictionary<string, (string, string)>
    {
        ["diagram"] = ("a Diagram", "{ \"source\": the flowchart as Mermaid text, every box and arrow of the parts in it }"),
        ["plan"] = ("a Plan", "{ \"steps\": [{ \"text\", \"owner\", \"done\": false }, …], a step for each thing to do in the parts }"),
    };

    /// <summary>cowork_canvas_open's <c>from</c> ({ canvasId, parts }) checked against the board as it is now: a whiteboard in this thread, and the parts
    /// still on it (those gone since are left out; none left is refused). Its section: the first section among the parts, else the one section
    /// every part is in.</summary>
    public static CanvasMadeFrom Resolve(SqliteConnection c, SharedDocuments docs, long threadId, JsonNode? from)
    {
        // models send ids as numbers or as text ("51"), and parts as a list or as one string ("s1 b2"): either is the same
        if (from is not JsonObject o || IdOf(o["canvasId"]) is not { } boardId)
            throw new CanvasRefusedException(400, "from says which whiteboard it's made from: { \"canvasId\": 51, \"parts\": [\"s1\"] }.");
        if (Canvases.Find(c, boardId) is not { Kind: WhiteboardCanvas.Id } board || board.ThreadId != threadId)
            throw new CanvasRefusedException(400, $"There's no whiteboard {boardId} in this thread to make it from.");
        var asked = (o["parts"] switch
        {
            JsonArray list => list.Select(p => p is JsonValue v && v.TryGetValue<string>(out var id) ? id.Trim() : null).OfType<string>(),
            JsonValue one when one.TryGetValue<string>(out var text) => text.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries),
            _ => [],
        }).Distinct().ToList();
        if (asked.Count == 0 || asked.Count > Dispatcher.MaxQuotedParts || asked.Any(p => !BoardLines.IsId(p)))
            throw new CanvasRefusedException(400, $"from names the parts it's made from by their ids, at most {Dispatcher.MaxQuotedParts}, like [\"s1\"].");
        IReadOnlyList<WhiteboardPart> parts;
        try { parts = WhiteboardLayout.Read(docs.Open(boardId).State); }
        catch (EditRefusedException e) { throw new CanvasRefusedException(400, e.Message); }
        var on = asked.Where(id => parts.Any(p => p.Id == id)).ToList();
        if (on.Count == 0) throw new CanvasRefusedException(400, $"None of {string.Join(" ", asked)} is on \"{board.Title}\" now: read it again with cowork_board_read.");
        return new CanvasMadeFrom(boardId, on, SectionOf(parts, on));
    }

    static long? IdOf(JsonNode? n) => n is JsonValue v
        ? v.TryGetValue<long>(out var id) ? id : v.TryGetValue<string>(out var text) && long.TryParse(text.Trim(), out var parsed) ? parsed : null
        : null;

    /// <summary>The section some parts are, or are in: the first section among them, else the one section all of them are in, else none.</summary>
    public static string? SectionOf(IReadOnlyList<WhiteboardPart> board, IReadOnlyList<string> ids)
    {
        var picked = ids.Select(id => board.FirstOrDefault(p => p.Id == id)).OfType<WhiteboardPart>().ToList();
        if (picked.FirstOrDefault(p => p.Kind == "section") is { } section) return section.Id;
        var holders = picked.Select(p => p.Section).Distinct().ToList();
        return holders is [{ } only] ? only : null;
    }

    sealed class Row
    {
        public long CanvasId { get; set; } public long BoardId { get; set; } public string Parts { get; set; } = "[]"; public string? Section { get; set; }
        public string Kind { get; set; } = ""; public string Title { get; set; } = ""; public long OpenedBy { get; set; } public long? Behalf { get; set; }
    }

    static string[] PartsOf(Row r) => JsonSerializer.Deserialize<string[]>(r.Parts) ?? [];

    /// <summary>Where a canvas came from, as GET /api/canvases/{id} says it, or null: the board (its id and title), the parts and their section.
    /// Whoever sees the canvas sees its thread, so sees the board too.</summary>
    public static object? Of(SqliteConnection c, long canvasId) =>
        c.Query<Row>(@"SELECT m.canvas_id AS CanvasId, m.board_id AS BoardId, m.parts, m.section, b.kind, b.title FROM canvases_made_from m
            JOIN canvases b ON b.id=m.board_id WHERE m.canvas_id=@canvasId", new { canvasId }).FirstOrDefault() is { } r
            ? new { canvasId = r.BoardId, title = r.Title, parts = PartsOf(r), section = r.Section }
            : null;

    /// <summary>What a board's parts turned into, oldest first: each canvas made from them (its id, kind and title, who made it and for whom), with
    /// the parts and their section.</summary>
    public static IEnumerable<object> TurnedInto(SqliteConnection c, long boardId) =>
        c.Query<Row>(@"SELECT m.canvas_id AS CanvasId, m.board_id AS BoardId, m.parts, m.section, n.kind, n.title, n.opened_by AS OpenedBy, n.behalf FROM canvases_made_from m
            JOIN canvases n ON n.id=m.canvas_id WHERE m.board_id=@boardId AND n.status='open' ORDER BY m.canvas_id", new { boardId })
            .Select(r => (object)new { canvasId = r.CanvasId, kind = r.Kind, title = r.Title, by = r.OpenedBy, behalf = r.Behalf, parts = PartsOf(r), section = r.Section })
            .ToList();
}
