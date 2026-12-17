using System.Globalization;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Transactions;
using YDotNet.Document.Types.Maps;

namespace CoWork.Server;

/// <summary>One part of a whiteboard, as its Yjs document holds it (web/src/whiteboard/layout.md). Fields a kind doesn't have are null; an
/// arrow has no place of its own (0, 0, 0, 0): it goes where its ends go.</summary>
/// <param name="Id">Its short id, its kind's letter and a number: <c>s1</c>, <c>n3</c>, <c>b2</c>, <c>a4</c>, <c>t1</c>, <c>k1</c>.</param>
/// <param name="Kind">section, sticky, shape, arrow, text or stroke.</param>
/// <param name="By">The member who made it.</param>
/// <param name="Section">The id of the section that holds it.</param>
/// <param name="From">The id of the part an arrow's start follows, or null when its start is a point (<paramref name="FromAt"/>).</param>
/// <param name="Points">A stroke's points, relative to its <paramref name="X"/>, <paramref name="Y"/>.</param>
/// <param name="Artifact">An image's artifact (one of the board's thread): the board holds the reference, never the picture.</param>
/// <param name="ArtifactVersion">The version of <paramref name="Artifact"/> the image shows.</param>
public sealed record WhiteboardPart(
    string Id, string Kind, long By, double X, double Y, double W, double H,
    string? Text = null, string? Color = null, string? Shape = null, string? Section = null,
    string? From = null, string? To = null, (double X, double Y)? FromAt = null, (double X, double Y)? ToAt = null,
    IReadOnlyList<(double X, double Y)>? Points = null, long? Artifact = null, int? ArtifactVersion = null);

/// <summary>
/// Reads a whiteboard's shared state (a Yjs document) without a browser, as the web's layout writes it (web/src/whiteboard/layout.ts, in words
/// in layout.md beside it): the root map <see cref="PartsName"/> holds every part by its id, each a map of plain fields. It gives typed parts in
/// drawing order (sections, images, strokes, arrows, shapes, stickies, text; each by number), leaving out what a reader can't use (an unknown kind, an
/// arrow whose part is gone) as the web does. Board lines for agents (slice 2) are built on it.
/// </summary>
public static class WhiteboardLayout
{
    public const int Version = 1;
    public const string PartsName = "parts";
    public const string BoardName = "board";

    /// <summary>The kinds, in drawing order: images under strokes, so a pen can circle what's in a photo.</summary>
    public static readonly string[] Kinds = ["section", "image", "stroke", "arrow", "shape", "sticky", "text"];
    /// <summary>Each kind's id letter.</summary>
    public static readonly IReadOnlyDictionary<string, char> Letter = new Dictionary<string, char>
    {
        ["section"] = 's', ["sticky"] = 'n', ["shape"] = 'b', ["arrow"] = 'a', ["text"] = 't', ["stroke"] = 'k', ["image"] = 'i',
    };
    static readonly string[] StickyColors = ["yellow", "pink", "green", "lilac"];
    static readonly string[] ShapeKinds = ["box", "pill", "diamond", "ellipse"];

    /// <summary>The number in a board id (n3 → 3), or 0 for anything else.</summary>
    public static int NumberOf(string id) =>
        id.Length >= 2 && char.IsAsciiLetterLower(id[0]) && id[1] != '0' && int.TryParse(id.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>Every part of a board, in drawing order.</summary>
    public static IReadOnlyList<WhiteboardPart> Read(byte[] state) => Read(ReadRaw(state).Parts);

    /// <summary>Every part of a board read from its fields (<see cref="ReadRaw"/>), in drawing order, leaving out what a reader can't use (an
    /// unknown kind, an arrow whose part is gone; a section that isn't there is read as none).</summary>
    public static IReadOnlyList<WhiteboardPart> Read(IReadOnlyDictionary<string, Dictionary<string, object>> raw)
    {
        var parts = new List<WhiteboardPart>();
        foreach (var (id, fields) in raw)
            if (PartOf(id, fields) is { } p) parts.Add(p);
        var ids = parts.ToDictionary(p => p.Id);
        return parts
            .Where(p => p.Kind != "arrow" || (p.From is null || ids.ContainsKey(p.From)) && (p.To is null || ids.ContainsKey(p.To)))
            .Select(p => p.Section is { } s && (!ids.TryGetValue(s, out var held) || held.Kind != "section") ? p with { Section = null } : p)
            .OrderBy(p => Array.IndexOf(Kinds, p.Kind)).ThenBy(p => NumberOf(p.Id)).ThenBy(p => p.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>A board's plain fields as they're stored: each part's (by its id: strings, doubles and longs; nested values left out) and the
    /// board's own (<see cref="BoardName"/>: its layout and the highest number given for each letter).</summary>
    public static (Dictionary<string, Dictionary<string, object>> Parts, Dictionary<string, object> Board) ReadRaw(byte[] state)
    {
        using var doc = DocumentText.Load(state);
        var map = doc.Map(PartsName);
        var board = doc.Map(BoardName);
        var parts = new Dictionary<string, Dictionary<string, object>>();
        using var tx = doc.ReadTransaction();
        foreach (var (id, value) in Entries(map, tx))
            if (value.Tag == OutputTag.Map) parts[id] = Plain(Entries(value.Map, tx));
        return (parts, Plain(Entries(board, tx)));
    }

    static Dictionary<string, object> Plain(IEnumerable<(string Key, Output Value)> entries)
    {
        var f = new Dictionary<string, object>();
        foreach (var (k, o) in entries)
            switch (o.Tag)
            {
                case OutputTag.String: f[k] = o.String; break;
                case OutputTag.Double: f[k] = o.Double; break;
                case OutputTag.Long: f[k] = o.Long; break;
            }
        return f;
    }

    static IEnumerable<(string Key, Output Value)> Entries(Map map, Transaction tx)
    {
        foreach (var e in map.Iterate(tx)) yield return (e.Key, e.Value);
    }

    /// <summary>One part from its fields, as the web's readPart reads it; null for one a reader can't use (an unknown kind).</summary>
    public static WhiteboardPart? PartOf(string id, IReadOnlyDictionary<string, object> f)
    {
        string? Str(string k) => f.TryGetValue(k, out var o) && o is string s ? s : null;
        double? Num(string k) => f.TryGetValue(k, out var o) ? o switch { double d => d, long l => l, _ => null } : null;
        var kind = Str("kind");
        if (kind is null || !Kinds.Contains(kind)) return null;
        var color = kind == "sticky" ? (StickyColors.Contains(Str("color")) ? Str("color") : "yellow") : null;
        var shape = kind == "shape" ? (ShapeKinds.Contains(Str("shape")) ? Str("shape") : "box") : null;
        var section = kind is "section" or "arrow" ? null : Str("section") is { Length: > 0 } s ? s : null;
        string? from = null, to = null;
        (double, double)? fromAt = null, toAt = null;
        if (kind == "arrow")
        {
            if (Str("from") is { Length: > 0 } a) from = a; else fromAt = (Num("fromX") ?? 0, Num("fromY") ?? 0);
            if (Str("to") is { Length: > 0 } b) to = b; else toAt = (Num("toX") ?? 0, Num("toY") ?? 0);
        }
        return new WhiteboardPart(id, kind, (long)(Num("by") ?? 0), Num("x") ?? 0, Num("y") ?? 0, Num("w") ?? 0, Num("h") ?? 0,
            Str("text"), color, shape, section, from, to, fromAt, toAt, kind == "stroke" ? ParsePoints(Str("points")) : null,
            kind == "image" ? (long)(Num("artifact") ?? 0) : null, kind == "image" ? (int)(Num("version") ?? 1) : null);
    }

    /// <summary>"x,y x,y …" as points; anything that isn't a pair of numbers is skipped.</summary>
    public static IReadOnlyList<(double X, double Y)> ParsePoints(string? s)
    {
        var points = new List<(double, double)>();
        foreach (var pair in (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = pair.Split(',');
            if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                points.Add((x, y));
        }
        return points;
    }
}
