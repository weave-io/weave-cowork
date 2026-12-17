using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>One end of an arrow in board lines: the part it follows (<c>b2</c>) or a point on the board (<c>1400,600</c>).</summary>
public sealed record BoardEnd(string? Id, (double X, double Y)? At = null)
{
    public override string ToString() => Id ?? $"{BoardLines.Num(At!.Value.X)},{BoardLines.Num(At!.Value.Y)}";
}

/// <summary>Where a part goes beside another (<c>below s1</c>, <c>right of b2</c>): only cowork_board_draw reads it, to place a new part.</summary>
public sealed record BoardBeside(string Relation, string Of);

/// <summary>
/// One line of a board (decision 11): a part as its kind, its id, and what a line says about it, each null when the line doesn't say it.
/// <c>sticky n3 pink "Card declined twice" (Sam) in s2 at 900,90 size 170x130</c>; <c>arrow a4 b3 → b5 "after 3 tries" (Rosa)</c>;
/// <c>drawing k1 (Rosa) in s1 at 480,162 size 230x120 circles b3</c>; <c>image i1 "office-whiteboard.jpg" (Rosa) at 900,660 size 320x240 artifact 7</c>.
/// </summary>
public sealed record BoardLine(
    string Kind, string Id, string? Style = null, string? Text = null, string? By = null, string? Section = null,
    (double X, double Y)? At = null, (double W, double H)? Size = null, BoardEnd? From = null, BoardEnd? To = null,
    IReadOnlyList<string>? Circles = null, IReadOnlyList<string>? Crosses = null, BoardBeside? Beside = null, long? Artifact = null);

/// <summary>A line that doesn't parse: which line (from 1) and why, in words an agent can act on.</summary>
public sealed record BoardLineError(int Line, string Why)
{
    public override string ToString() => $"line {Line}: {Why}";
}

/// <summary>
/// Board lines (whiteboard slice 2, decision 11): the one text form of a whiteboard, which agents read (cowork_board_read) and write back
/// (cowork_board_draw), printed and parsed here and nowhere else. A line per part, sections first, then each section's parts, then the parts in
/// no section, then arrows: its kind word, its id, its colour or shape, its text (quoted, with \" \\ and \n escaped), who made it in brackets,
/// the section it's in, where it sits and its size; an arrow's two ends (a part's id, or a point) with "→" between them; a pen stroke is
/// "a drawing" with what it circles or crosses; an image says its name and the artifact of the thread it shows (its picture is never in a line:
/// cowork_board_read's picture shows it). A drawing's ink (its points) stays the board's: lines don't carry it, and reading a line back leaves it
/// as it is. Printing a board and parsing it gives the same board; parsing printed lines and printing them gives the same lines.
/// </summary>
public static class BoardLines
{
    /// <summary>The word a line says for each kind (a stroke is "a drawing" in words).</summary>
    public static readonly IReadOnlyDictionary<string, string> Word = new Dictionary<string, string>
    {
        ["section"] = "section", ["sticky"] = "sticky", ["shape"] = "shape", ["arrow"] = "arrow", ["text"] = "text", ["stroke"] = "drawing", ["image"] = "image",
    };
    static readonly Dictionary<string, string> KindOfWord = Word.ToDictionary(kv => kv.Value, kv => kv.Key);
    public static readonly string[] StickyColors = ["yellow", "pink", "green", "lilac"];
    public static readonly string[] ShapeKinds = ["box", "pill", "diamond", "ellipse"];
    static readonly string[] Relations = ["below", "above", "left of", "right of"];
    static readonly Regex IdRx = new("^[a-z][1-9][0-9]{0,8}$", RegexOptions.CultureInvariant);

    /// <summary>Whether this is a board id: a kind's letter and a number (n3, b12).</summary>
    public static bool IsId(string? s) => s is not null && IdRx.IsMatch(s);

    /// <summary>A number as lines write it: at most one decimal, no trailing zeros.</summary>
    public static string Num(double v) => Math.Round(v, 1).ToString("0.#", CultureInfo.InvariantCulture);

    // ---- printing ----

    /// <summary>A board as lines, in their order (sections first; arrows last). <paramref name="nameOf"/> says who made a part (a person's first
    /// name, an agent's handle); <paramref name="only"/> picks the parts printed, while what a drawing circles is still read from the whole board.</summary>
    public static string Print(IReadOnlyList<WhiteboardPart> board, Func<long, string?> nameOf, Func<WhiteboardPart, bool>? only = null)
    {
        var shown = board.Where(p => only?.Invoke(p) ?? true).ToList();
        var sb = new StringBuilder();
        void Line(WhiteboardPart p) => sb.Append(Print(LineOf(p, board, nameOf))).Append('\n');
        var sections = shown.Where(p => p.Kind == "section").ToList();
        foreach (var s in sections)
        {
            Line(s);
            foreach (var p in shown.Where(p => p.Section == s.Id && p.Kind != "arrow")) Line(p);
        }
        var held = sections.Select(s => s.Id).ToHashSet();
        foreach (var p in shown.Where(p => p.Kind is not ("section" or "arrow") && (p.Section is null || !held.Contains(p.Section)))) Line(p);
        foreach (var p in shown.Where(p => p.Kind == "arrow")) Line(p);
        return sb.ToString();
    }

    /// <summary>One part as its line: what a drawing circles or crosses read from <paramref name="board"/>.</summary>
    public static BoardLine LineOf(WhiteboardPart p, IReadOnlyList<WhiteboardPart> board, Func<long, string?> nameOf)
    {
        var by = p.By > 0 ? nameOf(p.By) : null;
        if (p.Kind == "arrow")
            return new BoardLine("arrow", p.Id, Text: p.Text, By: by, From: new BoardEnd(p.From, p.FromAt), To: new BoardEnd(p.To, p.ToAt));
        var (circles, crosses) = p.Kind == "stroke" ? BoardGeometry.Marks(p, board) : (null, null);
        return new BoardLine(p.Kind, p.Id, p.Color ?? p.Shape, p.Kind == "stroke" ? null : p.Text, by, p.Section, (p.X, p.Y), (p.W, p.H),
            Circles: circles is { Count: > 0 } ? circles : null, Crosses: crosses is { Count: > 0 } ? crosses : null, Artifact: p.Artifact);
    }

    /// <summary>One line, as it's printed.</summary>
    public static string Print(BoardLine l)
    {
        var sb = new StringBuilder(Word.GetValueOrDefault(l.Kind, l.Kind)).Append(' ').Append(l.Id);
        if (l.From is not null && l.To is not null) sb.Append(' ').Append(l.From).Append(" → ").Append(l.To);
        if (l.Style is not null) sb.Append(' ').Append(l.Style);
        if (l.Text is not null) sb.Append(' ').Append(Quote(l.Text));
        if (l.By is not null) sb.Append(" (").Append(l.By).Append(')');
        if (l.Section is not null) sb.Append(" in ").Append(l.Section);
        if (l.Beside is not null) sb.Append(' ').Append(l.Beside.Relation).Append(' ').Append(l.Beside.Of);
        if (l.At is { } at) sb.Append(" at ").Append(Num(at.X)).Append(',').Append(Num(at.Y));
        if (l.Size is { } size) sb.Append(" size ").Append(Num(size.W)).Append('x').Append(Num(size.H));
        if (l.Artifact is { } artifact) sb.Append(" artifact ").Append(artifact.ToString(CultureInfo.InvariantCulture));
        if (l.Circles is { Count: > 0 }) sb.Append(" circles ").Append(string.Join(' ', l.Circles));
        if (l.Crosses is { Count: > 0 }) sb.Append(" crosses ").Append(string.Join(' ', l.Crosses));
        return sb.ToString();
    }

    /// <summary>Text in quotes, with what would end it or break the line escaped.</summary>
    public static string Quote(string s) =>
        "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";

    // ---- parsing ----

    /// <summary>Lines back into what each says. Blank lines and lines starting with # are skipped. Every line that doesn't parse is an error,
    /// with its number.</summary>
    public static (IReadOnlyList<BoardLine> Lines, IReadOnlyList<BoardLineError> Errors) Parse(string text)
    {
        var lines = new List<BoardLine>();
        var errors = new List<BoardLineError>();
        var n = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            n++;
            var s = raw.Trim();
            if (s.Length == 0 || s.StartsWith('#')) continue;
            if (ParseLine(s, out var why) is { } l) lines.Add(l); else errors.Add(new BoardLineError(n, why!));
        }
        return (lines, errors);
    }

    /// <summary>One line, or why it isn't one.</summary>
    public static BoardLine? ParseLine(string line, out string? why) => ParseLine(Tokens(line, out why) ?? [], ref why);

    internal enum T { Word, Quoted, Who, Arrow }
    internal sealed record Tok(T Kind, string Text);

    /// <summary>A line's words, quoted text, names in brackets and arrows; null (with why) when a quote or a bracket isn't closed.</summary>
    internal static List<Tok>? Tokens(string line, out string? why)
    {
        why = null;
        var toks = new List<Tok>();
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder();
                i++;
                var closed = false;
                while (i < line.Length)
                {
                    var d = line[i++];
                    if (d == '"') { closed = true; break; }
                    if (d == '\\' && i < line.Length)
                    {
                        var e = line[i++];
                        sb.Append(e switch { 'n' => '\n', 't' => '\t', _ => e });
                    }
                    else sb.Append(d);
                }
                if (!closed) { why = "a quote isn't closed: put text in \"…\", with \\\" for a quote inside it."; return null; }
                toks.Add(new Tok(T.Quoted, sb.ToString()));
                continue;
            }
            if (c == '(')
            {
                var end = line.IndexOf(')', i + 1);
                if (end < 0) { why = "a bracket isn't closed: who made a part goes in (…)."; return null; }
                toks.Add(new Tok(T.Who, line[(i + 1)..end].Trim()));
                i = end + 1;
                continue;
            }
            if (c == '→' || c == '⟶') { toks.Add(new Tok(T.Arrow, "→")); i++; continue; }
            if (c == '-' && i + 1 < line.Length && line[i + 1] == '>') { toks.Add(new Tok(T.Arrow, "→")); i += 2; continue; }
            var start = i;
            while (i < line.Length && !char.IsWhiteSpace(line[i]) && line[i] is not ('"' or '(' or '→' or '⟶') && !(line[i] == '-' && i + 1 < line.Length && line[i + 1] == '>')) i++;
            var word = line[start..i].TrimEnd(',', ';');
            if (word.Length > 0) toks.Add(new Tok(T.Word, word));
        }
        return toks;
    }

    static BoardLine? ParseLine(List<Tok> t, ref string? why)
    {
        if (why is not null) return null;
        if (t.Count == 0 || t[0].Kind != T.Word) { why = "a line starts with what it is: section, sticky, shape, arrow, text, drawing or image."; return null; }
        if (!KindOfWord.TryGetValue(t[0].Text.ToLowerInvariant(), out var kind)) { why = $"\"{t[0].Text}\" isn't a part of a board: a line starts with section, sticky, shape, arrow, text, drawing or image."; return null; }
        if (t.Count < 2 || t[1].Kind != T.Word || !IsId(t[1].Text)) { why = $"a {Word[kind]} needs its id after the word, like {WhiteboardLayout.Letter[kind]}4."; return null; }
        var id = t[1].Text;
        if (id[0] != WhiteboardLayout.Letter[kind]) { why = $"{id} isn't a {Word[kind]}'s id: a {Word[kind]}'s id starts with {WhiteboardLayout.Letter[kind]}, like {WhiteboardLayout.Letter[kind]}4."; return null; }
        var i = 2;
        BoardEnd? from = null, to = null;
        if (kind == "arrow" && i < t.Count && t[i].Kind == T.Word && !IsKeyword(t[i].Text))
        {
            if (!(i + 2 < t.Count && t[i + 1].Kind == T.Arrow && t[i + 2].Kind == T.Word && End(t[i].Text) is { } f && End(t[i + 2].Text) is { } e))
            { why = $"an arrow says its ends as \"arrow {id} b2 → b3\": each end a part's id or a point like 400,120."; return null; }
            (from, to, i) = (f, e, i + 3);
        }
        var rest = Clauses(t, i, kind, out why);
        if (rest is null) return null;
        return rest with { Kind = kind, Id = id, From = from, To = to };
    }

    static bool IsKeyword(string w) => w is "in" or "at" or "size" or "circles" or "crosses" or "below" or "above" or "left" or "right" or "artifact";

    /// <summary>A line's clauses after its head, in any order: a colour or a shape, its text, who made it, in, at, size, beside a part, and what a
    /// drawing circles or crosses.</summary>
    static BoardLine? Clauses(List<Tok> t, int i, string kind, out string? why)
    {
        why = null;
        var l = new BoardLine(kind, "");
        while (i < t.Count)
        {
            var tok = t[i];
            if (tok.Kind == T.Quoted) { if (l.Text is not null) { why = "a line has one text in quotes."; return null; } l = l with { Text = tok.Text }; i++; continue; }
            if (tok.Kind == T.Who) { l = l with { By = tok.Text }; i++; continue; }
            if (tok.Kind == T.Arrow) { why = kind == "arrow" ? "an arrow's ends come right after its id: arrow a4 b2 → b3." : "only an arrow has ends (→)."; return null; }
            var w = tok.Text.ToLowerInvariant();
            if (kind == "sticky" && StickyColors.Contains(w) || kind == "shape" && ShapeKinds.Contains(w)) { l = l with { Style = w }; i++; continue; }
            string? Next() => i + 1 < t.Count && t[i + 1].Kind == T.Word ? t[i + 1].Text : null;
            switch (w)
            {
                case "in":
                    if (Next() is not { } s || !(IsId(s) && s[0] == 's' || s == "none")) { why = "\"in\" names a section by its id, like in s2 (or in none)."; return null; }
                    l = l with { Section = s == "none" ? "" : s }; i += 2; continue;
                case "at":
                    if (Pair(Next(), ',') is not { } at) { why = "\"at\" says where on the board, like at 400,120."; return null; }
                    l = l with { At = at }; i += 2; continue;
                case "size":
                    if (Pair(Next(), 'x', '×') is not { } size || size.Item1 <= 0 || size.Item2 <= 0) { why = "\"size\" says how wide and how tall, like size 170x130."; return null; }
                    l = l with { Size = size }; i += 2; continue;
                case "artifact":
                    if (kind != "image") { why = "only an image shows an artifact."; return null; }
                    if (!long.TryParse(Next(), NumberStyles.None, CultureInfo.InvariantCulture, out var artifact) || artifact <= 0) { why = "\"artifact\" names the artifact an image shows by its number, like artifact 7."; return null; }
                    l = l with { Artifact = artifact }; i += 2; continue;
                case "circles" or "crosses":
                {
                    var ids = new List<string>();
                    i++;
                    while (i < t.Count && t[i].Kind == T.Word && IsId(t[i].Text)) ids.Add(t[i++].Text);
                    if (ids.Count == 0) { why = $"\"{w}\" names the parts it {w[..^2]}s, like {w} b2."; return null; }
                    l = w == "circles" ? l with { Circles = ids } : l with { Crosses = ids };
                    continue;
                }
                case "below" or "above" or "left" or "right":
                {
                    var relation = w;
                    var k = i + 1;
                    if (w is "left" or "right")
                    {
                        if (Next() is not { } of || !of.Equals("of", StringComparison.OrdinalIgnoreCase)) { why = $"say \"{w} of\" and a part's id, like {w} of b2."; return null; }
                        relation = $"{w} of"; k++;
                    }
                    if (k >= t.Count || t[k].Kind != T.Word || !IsId(t[k].Text)) { why = $"\"{relation}\" names a part by its id, like {relation} b2."; return null; }
                    l = l with { Beside = new BoardBeside(relation, t[k].Text) }; i = k + 1; continue;
                }
            }
            why = kind == "sticky" && !StickyColors.Contains(w) && i == 2 && !IsId(w) && w.All(char.IsLetter)
                ? $"\"{tok.Text}\" isn't a sticky's colour: yellow, pink, green or lilac."
                : kind == "shape" && i == 2 && w.All(char.IsLetter) && !IsKeyword(w)
                ? $"\"{tok.Text}\" isn't a shape: box, pill, diamond or ellipse."
                : $"\"{tok.Text}\" isn't something a line says: put text in quotes, and say in, at, size, below, above, left of, right of, circles, crosses or (for an image) artifact.";
            return null;
        }
        return l;
    }

    static BoardEnd? End(string w) => IsId(w) ? new BoardEnd(w) : Pair(w, ',') is { } at ? new BoardEnd(null, at) : null;

    static (double, double)? Pair(string? w, params char[] by)
    {
        if (w is null) return null;
        var parts = w.Split(by);
        return parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.IsFinite(a)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && double.IsFinite(b) ? (a, b) : null;
    }

    // ---- lines and parts ----

    /// <summary>A line as the part it says, for a line that says all of one (a printed one): <paramref name="idOf"/> says who a name is. A drawing's
    /// ink isn't in its line, so its points are null.</summary>
    public static WhiteboardPart ToPart(BoardLine l, Func<string, long> idOf)
    {
        var by = l.By is { } n ? idOf(n) : 0;
        if (l.Kind == "arrow")
            return new WhiteboardPart(l.Id, "arrow", by, 0, 0, 0, 0, Text: l.Text, From: l.From?.Id, To: l.To?.Id, FromAt: l.From?.Id is null ? l.From?.At : null, ToAt: l.To?.Id is null ? l.To?.At : null);
        var (x, y) = l.At ?? (0, 0);
        var (w, h) = l.Size ?? (0, 0);
        return new WhiteboardPart(l.Id, l.Kind, by, x, y, w, h, Text: l.Text, Color: l.Kind == "sticky" ? l.Style ?? "yellow" : null,
            Shape: l.Kind == "shape" ? l.Style ?? "box" : null, Section: l.Section is { Length: > 0 } s ? s : null, Artifact: l.Kind == "image" ? l.Artifact : null);
    }
}
