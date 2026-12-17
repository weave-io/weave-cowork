using System.Globalization;
using System.Text;

namespace CoWork.Server;

/// <summary>What a step did, or why it can't be done: the lines that don't work (nothing changes then), what it did in words ("made a section
/// "What support hears", moved 4 stickies"), the new parts whose id isn't the one the agent wrote (someone took it meanwhile), the parts it
/// touched, and where it drew (for the agent's cursor).</summary>
public sealed record DrawOutcome(IReadOnlyList<BoardLineError> Errors, string Summary, IReadOnlyDictionary<string, string> Renamed,
    IReadOnlyList<string> Touched, (double X, double Y)? Where);

/// <summary>
/// Draw (whiteboard slice 2, decision 5 and 11): an agent's change to a board as board lines, applied as one step. Each line is one of:
/// <list type="bullet">
/// <item>a part's line (as cowork_board_read prints it): a part already there changes to what the line says (what it leaves unsaid stays); a new id
/// adds a part, placed where the line says (at, in a section, below/above/left of/right of a part) or else beside the board;</item>
/// <item><c>move n1 n2 to 400,120</c>, <c>move n1 by 0,80</c>, <c>move n1 n2 into s2</c>, <c>move n4 below n3</c>;</item>
/// <item><c>group n1 n2 n3 into s3 "What support hears"</c>: the parts into a section (a new one around them), laid out in it;</item>
/// <item><c>connect n5 → b2 "split here"</c>: a new arrow;</item>
/// <item><c>lay out s2</c> or <c>lay out n1 n2 n3 in a row</c> (or in a column, or in a grid);</item>
/// <item><c>remove n3 a2</c>.</item>
/// </list>
/// Parts are named by id, never by a place alone. It keeps the layout's rules, as the browser does (web/src/whiteboard/geometry.ts): moving a
/// section moves what it holds; a part put down is in the section that holds its middle; a section drawn or resized takes in what's in it.
/// </summary>
public static class BoardDraw
{
    public const int MaxLines = 200;
    public const int MaxText = 2000;
    const double Gap = 24, Pad = 24;
    static readonly (double W, double H) StickySize = (170, 130), ShapeSize = (160, 72), SectionSize = (480, 320);

    public static DrawOutcome Apply(BoardEdit board, string steps, long by) => new Drawing(board, by).Run(steps);

    sealed class Drawing(BoardEdit b, long by)
    {
        readonly List<BoardLineError> _errors = [];
        readonly Dictionary<string, string> _renamed = [];
        /// <summary>Sections added without a place: placed around what goes into them, or beside the board, by the end of the step.</summary>
        readonly List<string> _unplaced = [];
        /// <summary>Parts whose section the step said: settling where they're put down doesn't change it.</summary>
        readonly HashSet<string> _told = [];
        readonly HashSet<string> _moved = [];
        readonly HashSet<string> _resized = [];
        int _line;

        void Fail(string why) => _errors.Add(new BoardLineError(_line, why));

        public DrawOutcome Run(string steps)
        {
            var lines = steps.Replace("\r", "").Split('\n');
            if (lines.Count(l => l.Trim().Length > 0) > MaxLines) return new([new BoardLineError(0, $"One step is at most {MaxLines} lines: draw the rest in another.")], "", _renamed, [], null);
            foreach (var raw in lines)
            {
                _line++;
                var s = raw.Trim();
                if (s.Length == 0 || s.StartsWith('#')) continue;
                if (s.StartsWith("- ")) s = s[2..].Trim();
                try { Step(s); }
                catch (Refused e) { Fail(e.Message); }
            }
            foreach (var id in _unplaced.ToList()) Place(id);
            Gather();
            Settle();
            if (_errors.Count > 0) return new(_errors, "", _renamed, [], null);
            var changes = b.Changes();
            if (changes.Count == 0) return new([new BoardLineError(0, "That step changes nothing on the board.")], "", _renamed, [], null);
            var touched = changes.Select(c => c.Id).ToList();
            var rects = touched.Select(b.Part).Where(p => p is { Kind: not "arrow" }).Select(p => BoardGeometry.Rect(p!)).ToList();
            return new([], Summary(changes, id => b.Part(id)?.Kind), _renamed, touched, rects.Count > 0 ? BoardRect.Around(rects).Centre : null);
        }

        sealed class Refused(string why) : Exception(why);

        // ---- the verbs ----

        void Step(string line)
        {
            var toks = BoardLines.Tokens(line, out var why) ?? throw new Refused(why!);
            var verb = toks[0].Kind == BoardLines.T.Word ? toks[0].Text.ToLowerInvariant() : "";
            switch (verb)
            {
                case "remove" or "delete":
                    b.Remove(Ids(toks, 1, out _, min: 1, what: "remove names the parts to take off the board, like remove n3 a2."));
                    return;
                case "move": Move(toks); return;
                case "group": Group(toks); return;
                case "connect": Connect(toks); return;
                case "lay" when toks.Count > 1 && toks[1].Text.Equals("out", StringComparison.OrdinalIgnoreCase): LayOut(toks, 2); return;
                case "layout": LayOut(toks, 1); return;
            }
            var l = BoardLines.ParseLine(line, out why) ?? throw new Refused(why!);
            if (l.Text is { Length: > MaxText }) throw new Refused($"A part's text is at most {MaxText} characters.");
            if (Resolve(l.Id) is { } id) Change(id, l); else Add(l);
        }

        /// <summary>The ids from <paramref name="at"/> on, each one on the board (or added in this step), until a word that isn't an id.</summary>
        List<string> Ids(List<BoardLines.Tok> t, int at, out int next, int min, string what)
        {
            var ids = new List<string>();
            var i = at;
            while (i < t.Count && t[i].Kind == BoardLines.T.Word && BoardLines.IsId(t[i].Text)) ids.Add(Known(t[i++].Text));
            next = i;
            if (ids.Count < min) throw new Refused(what);
            return ids;
        }

        string? Resolve(string id) => b.Parts.ContainsKey(_renamed.GetValueOrDefault(id, id)) ? _renamed.GetValueOrDefault(id, id) : null;

        string Known(string id) => Resolve(id) ?? throw new Refused(
            id.Length > 1 && WhiteboardLayout.NumberOf(id) <= b.Highest(id[0])
                ? $"{id} isn't on the board (it was removed, or never was): read the board again with cowork_board_read."
                : $"{id} isn't on the board: read it again with cowork_board_read, and add a part with a line of its own, like sticky {id} \"…\".");

        void Move(List<BoardLines.Tok> t)
        {
            const string how = "move names the parts, then where: to 400,120, by 0,80, into s2, or below, above, left of or right of a part.";
            var ids = Ids(t, 1, out var i, min: 1, what: how);
            if (i >= t.Count) throw new Refused(how);
            var w = t[i].Text.ToLowerInvariant();
            string? Word(int k) => k < t.Count && t[k].Kind == BoardLines.T.Word ? t[k].Text : null;
            switch (w)
            {
                case "to" when Pair(Word(i + 1), ',') is { } to:
                {
                    var r = Bounds(ids);
                    MoveBy(ids, to.X - r.X, to.Y - r.Y);
                    return;
                }
                case "by" when Pair(Word(i + 1), ',') is { } d: MoveBy(ids, d.X, d.Y); return;
                case "into" when Word(i + 1) is { } s: MoveInto(ids, Section(s), layOut: false); return;
                case "below" or "above": MoveBeside(ids, w, Known(Word(i + 1) ?? throw new Refused(how))); return;
                case "left" or "right" when Word(i + 1)?.ToLowerInvariant() == "of": MoveBeside(ids, $"{w} of", Known(Word(i + 2) ?? throw new Refused(how))); return;
            }
            throw new Refused(how);
        }

        void Group(List<BoardLines.Tok> t)
        {
            const string how = "group names the parts and a section: group n1 n2 n3 into s3 \"What support hears\" (a new section with its name, or one on the board).";
            var ids = new List<string>();
            var i = 1;
            while (i < t.Count && t[i].Kind == BoardLines.T.Word && BoardLines.IsId(t[i].Text)) ids.Add(Known(t[i++].Text));
            if (ids.Count == 0 || i + 1 >= t.Count || !t[i].Text.Equals("into", StringComparison.OrdinalIgnoreCase) || t[i + 1].Kind != BoardLines.T.Word) throw new Refused(how);
            var name = i + 2 < t.Count && t[i + 2].Kind == BoardLines.T.Quoted ? t[i + 2].Text : null;
            var sid = t[i + 1].Text;
            if (Resolve(sid) is null)
            {
                if (!BoardLines.IsId(sid) || sid[0] != 's') throw new Refused("a section's id starts with s, like s3.");
                Add(new BoardLine("section", sid, Text: name ?? "Section"));
            }
            else if (name is not null) b.Set(Section(sid), "text", name);
            MoveInto(ids, Section(sid), layOut: true);
        }

        void Connect(List<BoardLines.Tok> t)
        {
            const string how = "connect names its two ends: connect n5 → b2 \"its label\" (each end a part's id or a point like 400,120).";
            if (t.Count < 4 || t[2].Kind != BoardLines.T.Arrow) throw new Refused(how);
            var label = t.Count > 4 && t[4].Kind == BoardLines.T.Quoted ? t[4].Text : null;
            var letter = WhiteboardLayout.Letter["arrow"];
            Add(new BoardLine("arrow", $"{letter}{b.Highest(letter) + 1}", Text: label, From: End(t[1].Text) ?? throw new Refused(how), To: End(t[3].Text) ?? throw new Refused(how)));
        }

        void LayOut(List<BoardLines.Tok> t, int at)
        {
            const string how = "lay out names a section or parts, and how: lay out s2, or lay out n1 n2 n3 in a row (or in a column, or in a grid).";
            var ids = Ids(t, at, out var i, min: 1, what: how);
            var rest = string.Join(' ', t.Skip(i).Select(x => x.Text.ToLowerInvariant()));
            var shape = rest switch { "" or "in a grid" or "as a grid" => "grid", "in a row" or "as a row" => "row", "in a column" or "as a column" => "column", _ => throw new Refused(how) };
            if (ids.Count == 1 && b.Part(ids[0]) is { Kind: "section" } s)
            {
                var held = Held(s.Id);
                if (held.Count == 0) return;
                Arrange(held, (s.X + Pad, s.Y + Pad), shape);
                Fit(s.Id, exactly: true);
                return;
            }
            var items = ids.Where(id => b.Part(id) is { Kind: not "arrow" }).ToList();
            var r = Bounds(items);
            Arrange(items, (r.X, r.Y), shape);
            foreach (var sid in items.Select(id => b.Part(id)?.Section).OfType<string>().Distinct().ToList()) Fit(sid, exactly: false);
        }

        // ---- a part's line ----

        void Change(string id, BoardLine l)
        {
            var p = b.Part(id)!;
            if (p.Kind != l.Kind) throw new Refused($"{id} is a {BoardLines.Word[p.Kind]}, not a {BoardLines.Word[l.Kind]}.");
            if (l.Artifact is { } shows && shows != p.Artifact) throw new Refused($"{id} shows artifact {p.Artifact}: an image keeps the picture it shows (move it, resize it or remove it).");
            if (l.Text is { } text) b.Set(id, "text", text.Length == 0 && p.Kind == "arrow" ? null : text);
            if (l.Style is { } style) b.Set(id, p.Kind == "sticky" ? "color" : "shape", style);
            if (p.Kind == "arrow")
            {
                if (l.From is { } f) SetEnd(id, "from", f);
                if (l.To is { } e) SetEnd(id, "to", e);
                return;
            }
            if (l.Size is { } size)
            {
                b.Set(id, "w", size.W); b.Set(id, "h", size.H);
                if (p.Kind == "section") _resized.Add(id);
            }
            if (l.At is { } at) { MoveBy([id], at.X - p.X, at.Y - p.Y); if (l.Section is { } told) Tell(id, told); }
            else if (l.Beside is { } beside) MoveBeside([id], beside.Relation, Known(beside.Of));
            else if (l.Section is "") { b.Set(id, "section", null); _told.Add(id); }
            else if (l.Section is { } s && s != p.Section) MoveInto([id], Section(s), layOut: false);
        }

        void Tell(string id, string section)
        {
            if (section.Length == 0) b.Set(id, "section", null);
            else b.Set(id, "section", Section(section));
            _told.Add(id);
        }

        void Add(BoardLine l)
        {
            if (l.Kind == "image") throw new Refused("an image comes onto the board when someone drops or pastes one: you can move, resize or remove one that's there.");
            var letter = WhiteboardLayout.Letter[l.Kind];
            if (WhiteboardLayout.NumberOf(l.Id) <= b.Highest(letter))
                throw new Refused($"{l.Id} isn't on the board (it was removed, or someone took its number): a new {BoardLines.Word[l.Kind]} takes {letter}{b.Highest(letter) + 1}.");
            var f = new Dictionary<string, object> { ["by"] = by };
            if (l.Text is { } text) f["text"] = text;
            string id;
            switch (l.Kind)
            {
                case "arrow":
                    if (l.From is null || l.To is null) throw new Refused($"a new arrow says its two ends: arrow {l.Id} n5 → b2.");
                    id = b.Add("arrow", f);
                    _renamed[l.Id] = id;
                    SetEnd(id, "from", l.From); SetEnd(id, "to", l.To);
                    return;
                case "stroke":
                    id = AddDrawing(l, f);
                    break;
                default:
                    if (l.Kind == "sticky") f["color"] = l.Style ?? "yellow";
                    if (l.Kind == "shape") f["shape"] = l.Style ?? "box";
                    if (l.Kind == "section" && !f.ContainsKey("text")) f["text"] = "Section";
                    var (w, h) = l.Size ?? l.Kind switch { "sticky" => StickySize, "shape" => ShapeSize, "section" => SectionSize, _ => TextSize(l.Text ?? "") };
                    f["w"] = w; f["h"] = h;
                    if (l.At is { } at) { f["x"] = at.X; f["y"] = at.Y; }
                    id = b.Add(l.Kind, f);
                    break;
            }
            _renamed[l.Id] = id;
            if (l.Kind == "section")
            {
                if (l.At is null) _unplaced.Add(id); else _resized.Add(id);
                return;
            }
            if (l.Kind == "stroke") { if (l.Section is { } ds) Tell(id, ds); return; }
            if (l.At is not null) { _moved.Add(id); if (l.Section is { } told) Tell(id, told); return; }
            if (l.Section is { Length: > 0 } s) { MoveInto([id], Section(s), layOut: false, fresh: true); return; }
            var p = b.Part(id)!;
            var spot = l.Beside is { } beside ? BesideOf(Known(beside.Of), beside.Relation, p.W, p.H) : BesideTheBoard(p.W, p.H, id);
            b.SetRect(id, spot.X, spot.Y);
            _moved.Add(id);
        }

        /// <summary>A new drawing marks parts: a ring around what it circles, a stroke through what it crosses.</summary>
        string AddDrawing(BoardLine l, Dictionary<string, object> f)
        {
            var marks = (l.Circles ?? []).Concat(l.Crosses ?? []).Select(Known).ToList();
            if (marks.Count == 0) throw new Refused($"a new drawing says what it circles or crosses: drawing {l.Id} circles b2.");
            var r = Bounds(marks).Grow(14);
            var pts = new List<(double X, double Y)>();
            if (l.Circles is { Count: > 0 })
                for (var k = 0; k <= 32; k++)
                {
                    var a = Math.PI * 2 * k / 32 - Math.PI / 2;
                    pts.Add((r.Centre.X + r.W / 2 * Math.Cos(a), r.Centre.Y + r.H / 2 * Math.Sin(a)));
                }
            else pts.AddRange([(r.X, r.Bottom), (r.Right, r.Y)]);
            var x = pts.Min(p => p.X) - 3; var y = pts.Min(p => p.Y) - 3;
            f["x"] = x; f["y"] = y; f["w"] = pts.Max(p => p.X) + 3 - x; f["h"] = pts.Max(p => p.Y) + 3 - y;
            f["points"] = string.Join(' ', pts.Select(p => $"{BoardLines.Num(p.X - x)},{BoardLines.Num(p.Y - y)}"));
            return b.Add("stroke", f);
        }

        void SetEnd(string id, string end, BoardEnd e)
        {
            if (e.Id is { } part)
            {
                var to = Known(part);
                if (b.Part(to)?.Kind == "arrow") throw new Refused($"an arrow's end follows a part, not another arrow ({to}).");
                b.Set(id, end, to); b.Set(id, end + "X", null); b.Set(id, end + "Y", null);
            }
            else { b.Set(id, end, null); b.Set(id, end + "X", e.At!.Value.X); b.Set(id, end + "Y", e.At!.Value.Y); }
        }

        string Section(string sid)
        {
            var id = Known(sid);
            if (b.Part(id)?.Kind != "section") throw new Refused($"{sid} isn't a section: parts go into a section (an id starting with s).");
            return id;
        }

        static BoardEnd? End(string w) => BoardLines.ParseLine($"arrow a1 {w} → 0,0", out _)?.From;

        static (double X, double Y)? Pair(string? w, char by)
        {
            var parts = w?.Split(by);
            return parts is { Length: 2 } && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var c) && double.IsFinite(a) && double.IsFinite(c) ? (a, c) : null;
        }

        static (double W, double H) TextSize(string text)
        {
            var lines = (text.Length == 0 ? " " : text).Split('\n');
            return (Math.Ceiling(lines.Max(l => l.Length) * 9.6) + 8, lines.Length * 24 + 4);
        }

        // ---- the layout's rules ----

        List<string> Held(string sid) => b.Typed.Where(p => p.Section == sid && BoardGeometry.HeldBySections(p.Kind)).Select(p => p.Id).ToList();

        BoardRect Bounds(IEnumerable<string> ids)
        {
            var rects = ids.Select(b.Part).Where(p => p is { Kind: not "arrow" }).Select(p => BoardGeometry.Rect(p!)).ToList();
            if (rects.Count == 0) throw new Refused("an arrow goes where its ends go: move the parts it follows instead.");
            return BoardRect.Around(rects);
        }

        /// <summary>Moves parts, everything a moved section holds, and the free ends of moved arrows.</summary>
        void MoveBy(IEnumerable<string> ids, double dx, double dy)
        {
            var moving = ids.ToHashSet();
            foreach (var p in b.Typed) if (p.Section is { } s && moving.Contains(s)) moving.Add(p.Id);
            foreach (var id in moving)
            {
                var p = b.Part(id);
                if (p is null) continue;
                if (p.Kind != "arrow") { b.SetRect(id, p.X + dx, p.Y + dy); _moved.Add(id); continue; }
                if (p.FromAt is { } fa) { b.Set(id, "fromX", fa.X + dx); b.Set(id, "fromY", fa.Y + dy); }
                if (p.ToAt is { } ta) { b.Set(id, "toX", ta.X + dx); b.Set(id, "toY", ta.Y + dy); }
            }
        }

        void MoveBeside(List<string> ids, string relation, string of)
        {
            var r = Bounds(ids);
            var spot = BesideOf(of, relation, r.W, r.H);
            MoveBy(ids, spot.X - r.X, spot.Y - r.Y);
        }

        (double X, double Y) BesideOf(string of, string relation, double w, double h)
        {
            var o = b.Part(of)!;
            if (o.Kind == "section" && _unplaced.Contains(of)) Place(of);
            var r = o.Kind == "arrow" ? Bounds([o.From ?? o.To ?? of]) : BoardGeometry.Rect(b.Part(of)!);
            var label = o.Kind == "section" ? BoardGeometry.SectionLabel : 0;
            return relation switch
            {
                "below" => (r.X, r.Bottom + 40),
                "above" => (r.X, r.Y - label - 40 - h),
                "left of" => (r.X - 40 - w, r.Y),
                _ => (r.Right + 40, r.Y),
            };
        }

        /// <summary>A free place for a part beside everything on the board (to its right), not over anything.</summary>
        (double X, double Y) BesideTheBoard(double w, double h, string except)
        {
            var placed = b.Typed.Where(p => p.Id != except && p.Kind != "arrow" && !_unplaced.Contains(p.Id)).Select(BoardGeometry.Rect).ToList();
            if (placed.Count == 0) return (0, 0);
            var all = BoardRect.Around(placed);
            return FreeSpot((all.Right + 80, all.Y), Math.Max(w, StickySize.W * 3 + Gap * 2), w, h, placed);
        }

        /// <summary>The first place, row by row from <paramref name="origin"/> within <paramref name="width"/>, where a part this size is over nothing.</summary>
        static (double X, double Y) FreeSpot((double X, double Y) origin, double width, double w, double h, List<BoardRect> taken)
        {
            for (var y = origin.Y; y < origin.Y + 20000; y += Gap)
                for (var x = origin.X; x == origin.X || x + w <= origin.X + width; x += Gap)
                    if (!taken.Any(t => t.Grow(Gap / 2).Overlaps(new BoardRect(x, y, w, h)))) return (x, y);
            return origin;
        }

        /// <summary>Puts parts in a section. A section not placed yet is placed around them; else they go into it where there's room (as a
        /// block), or, laid out, in a grid below what it holds; either way it grows to hold them.</summary>
        void MoveInto(List<string> ids, string sid, bool layOut, bool fresh = false)
        {
            foreach (var id in ids)
            {
                var k = b.Part(id)!.Kind;
                if (k == "section") throw new Refused($"{id} is a section: sections aren't in sections.");
                if (k == "arrow") throw new Refused($"{id} is an arrow: an arrow goes where its ends go.");
            }
            if (_unplaced.Contains(sid) && !fresh)
            {
                // a section not placed yet goes around what's put in it
                foreach (var id in ids) { b.Set(id, "section", sid); _told.Add(id); }
                Place(sid);
                if (layOut) { var s0 = b.Part(sid)!; Arrange(ids, (s0.X + Pad, s0.Y + Pad), "grid"); Fit(sid, exactly: true); }
                return;
            }
            Place(sid);
            var others = Held(sid).Except(ids).ToList();
            foreach (var id in ids) { b.Set(id, "section", sid); _told.Add(id); }
            var s = b.Part(sid)!;
            var area = BoardGeometry.Rect(s);
            var below = others.Count == 0 ? s.Y + Pad : BoardRect.Around(others.Select(o => BoardGeometry.Rect(b.Part(o)!))).Bottom + Gap;
            if (layOut) Arrange(ids, (s.X + Pad, below), "grid");
            else
            {
                var block = Bounds(ids);
                if (fresh || !(area.Contains((block.X, block.Y)) && area.Contains((block.Right, block.Bottom))))
                {
                    var taken = others.Select(o => BoardGeometry.Rect(b.Part(o)!)).ToList();
                    var spot = FreeSpot((s.X + Pad, s.Y + Pad), Math.Max(s.W - Pad * 2, block.W), block.W, block.H, taken);
                    MoveBy(ids, spot.X - block.X, spot.Y - block.Y);
                }
            }
            Fit(sid, exactly: false);
        }

        /// <summary>Places a section added without a place: around what it holds, or beside the board.</summary>
        void Place(string sid)
        {
            if (!_unplaced.Remove(sid)) return;
            var held = Held(sid);
            var s = b.Part(sid)!;
            if (held.Count > 0)
            {
                var r = BoardRect.Around(held.Select(h => BoardGeometry.Rect(b.Part(h)!))).Grow(Pad);
                b.SetRect(sid, r.X, r.Y, r.W, r.H);
            }
            else
            {
                var spot = BesideTheBoard(s.W, s.H + BoardGeometry.SectionLabel, sid);
                b.SetRect(sid, spot.X, spot.Y + BoardGeometry.SectionLabel);
            }
            _resized.Add(sid);
        }

        /// <summary>Lays parts out from a corner, in the order they read (top to bottom, left to right): in a grid, a row or a column.</summary>
        void Arrange(List<string> ids, (double X, double Y) origin, string shape)
        {
            var items = ids.Select(id => b.Part(id)!).Where(p => p.Kind != "arrow").OrderBy(p => Math.Round(p.Y / 40)).ThenBy(p => p.X).ToList();
            if (items.Count == 0) return;
            var cols = shape switch { "row" => items.Count, "column" => 1, _ => (int)Math.Ceiling(Math.Sqrt(items.Count)) };
            var cw = items.Max(p => p.W); var ch = items.Max(p => p.H);
            for (var k = 0; k < items.Count; k++)
            {
                var p = b.Part(items[k].Id)!;
                MoveBy([p.Id], origin.X + k % cols * (cw + Gap) - p.X, origin.Y + k / cols * (ch + Gap) - p.Y);
            }
        }

        /// <summary>A section around what it holds: exactly (with room around), or grown to hold it.</summary>
        void Fit(string sid, bool exactly)
        {
            var held = Held(sid);
            if (held.Count == 0) return;
            var s = b.Part(sid)!;
            var need = BoardRect.Around(held.Select(h => BoardGeometry.Rect(b.Part(h)!))).Grow(Pad);
            var r = exactly ? need : BoardRect.Around([BoardGeometry.Rect(s), need]);
            if (r == BoardGeometry.Rect(s)) return;
            b.SetRect(sid, r.X, r.Y, r.W, r.H);
            _resized.Add(sid);
        }

        /// <summary>A section drawn, placed or resized takes in what has its middle in it, and lets go of what no longer does.</summary>
        void Gather()
        {
            foreach (var sid in _resized)
            {
                if (b.Part(sid) is not { Kind: "section" } s) continue;
                var area = BoardGeometry.Rect(s);
                var others = b.Typed.Where(o => o.Kind == "section" && o.Id != sid).ToList();
                foreach (var p in b.Typed)
                {
                    if (!BoardGeometry.HeldBySections(p.Kind) || _told.Contains(p.Id)) continue;
                    var mid = BoardGeometry.Rect(p).Centre;
                    var smaller = others.Any(o => BoardGeometry.Rect(o).Contains(mid) && o.W * o.H < s.W * s.H);
                    if (area.Contains(mid) && !smaller && p.Section != sid) b.Set(p.Id, "section", sid);
                    else if (!area.Contains(mid) && p.Section == sid) b.Set(p.Id, "section", BoardGeometry.SectionAt(others, mid)?.Id);
                }
            }
        }

        /// <summary>Each part put down is in the section that holds its middle (one moved with its section stays in it).</summary>
        void Settle()
        {
            foreach (var id in _moved)
            {
                if (_told.Contains(id) || b.Part(id) is not { } p || !BoardGeometry.HeldBySections(p.Kind)) continue;
                if (p.Section is { } held && _moved.Contains(held)) continue;
                var s = BoardGeometry.SectionAt(b.Typed, BoardGeometry.Rect(p).Centre)?.Id;
                if (s != p.Section) b.Set(id, "section", s);
            }
        }
    }

    // ---- what a step did, in words ----

    static readonly Dictionary<string, (string One, string Many)> Nouns = new()
    {
        ["section"] = ("a section", "sections"), ["sticky"] = ("a sticky", "stickies"), ["shape"] = ("a shape", "shapes"),
        ["arrow"] = ("an arrow", "arrows"), ["text"] = ("some text", "pieces of text"), ["stroke"] = ("a drawing", "drawings"),
    };

    /// <summary>"made a section "What support hears", moved 4 stickies, added a sticky and an arrow": what a step did, for people and the agent.</summary>
    public static string Summary(IReadOnlyList<PartChange> changes, Func<string, string?> kindOf)
    {
        string KindOf(PartChange c) => (c.After ?? c.Before)?.GetValueOrDefault("kind") as string ?? kindOf(c.Id) ?? "";
        (string One, string Many) Noun(string kind) => Nouns.TryGetValue(kind, out var n) ? n : ("a part", "parts");
        string Count(IEnumerable<PartChange> cs) => And(cs.GroupBy(KindOf).OrderBy(g => Array.IndexOf(WhiteboardLayout.Kinds, g.Key))
            .Select(g => g.Count() == 1 ? Noun(g.Key).One : $"{g.Count()} {Noun(g.Key).Many}"));
        var said = new List<string>();
        var added = changes.Where(c => c.Before is null).ToList();
        var sections = added.Where(c => KindOf(c) == "section").ToList();
        if (sections.Count == 1) said.Add($"made a section \"{sections[0].After!.GetValueOrDefault("text")}\"");
        else if (sections.Count > 1) said.Add($"made {sections.Count} sections");
        if (added.Count > sections.Count) said.Add("added " + Count(added.Where(c => KindOf(c) != "section")));
        var changed = changes.Where(c => c.Before is not null && c.After is not null).ToList();
        // moved: put somewhere else, or into or out of a section (a part already where a section's layout puts it moved into it all the same)
        var moved = changed.Where(c => c.After!.ContainsKey("x") || c.After.ContainsKey("y") || c.After.ContainsKey("section") || c.Before!.ContainsKey("section")).ToList();
        if (moved.Count > 0) said.Add("moved " + Count(moved));
        var rest = changed.Except(moved).Where(c => c.After!.Keys.Concat(c.Before!.Keys).Any(k => k != "section")).ToList();
        if (rest.Count > 0) said.Add("changed " + Count(rest));
        var removed = changes.Where(c => c.After is null).ToList();
        if (removed.Count > 0) said.Add("removed " + Count(removed));
        return said.Count == 0 ? "changed the board" : string.Join(", ", said);
    }

    static string And(IEnumerable<string> items)
    {
        var l = items.ToList();
        return l.Count <= 1 ? string.Concat(l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1];
    }
}
