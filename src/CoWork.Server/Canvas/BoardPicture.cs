using System.Globalization;
using System.Reflection;
using System.Text;
using System.Xml;
using SkiaSharp;
using Svg.Skia;
using Svg.Skia.TypefaceProviders;

namespace CoWork.Server;

/// <summary>An image part's picture, as an artifact holds it: its bytes and their content type.</summary>
public sealed record BoardImage(byte[] Bytes, string ContentType);

/// <summary>A board's picture as a PNG, and its size in pixels.</summary>
public sealed record BoardPng(byte[] Bytes, int Width, int Height);

/// <summary>
/// A picture of a whiteboard, or of one section of it, drawn by the server for agents (whiteboard slice 3: cowork_board_read's picture). It is
/// drawn from the board's parts as the web draws them (web/src/components/canvas/whiteboard/WhiteboardView.vue, light theme), with each part's id
/// beside it so an agent can match the picture to its board lines: to see what a drawing circles, or what's in a photo.
/// <para><see cref="Svg"/> writes a standalone SVG (no CSS variables, no foreignObject, nothing outside it: an image is a data URI);
/// <see cref="Png"/> rasterises it with no browser (Svg.Skia on SkiaSharp), in Inter, the board's font, embedded in the server
/// (Canvas/fonts, OFL), never a system font.</para>
/// </summary>
public static class BoardPicture
{
    // the board's tokens, light theme (web/src/app.css over web/src/assets/main.css's light theme)
    const string Board = "#F5F4F2", Ink = "#1A1918", Muted = "#67645F", ShapeFill = "#FFFFFF", StickyInk = "#1A1918";
    const string Line = Ink;                       // --shape-line, --section-fill, --section-line and --board-dot are the text at an opacity
    const string ShapeLineOpacity = ".42", SectionFillOpacity = ".035", SectionLineOpacity = ".16", DotOpacity = ".11";
    static readonly IReadOnlyDictionary<string, string> Sticky = new Dictionary<string, string>
    {
        ["yellow"] = "#fde68a", ["pink"] = "#fbcfe8", ["green"] = "#bbf7d0", ["lilac"] = "#ddd6fe",
    };

    /// <summary>A member's colour, as web/src/avatarColors.ts picks it: a drawing is in its maker's colour, as on screen.</summary>
    public static readonly string[] AvatarColors = ["#4F46E5", "#0F766E", "#C2410C", "#BE185D", "#1D4ED8", "#7E22CE", "#4D7C0F", "#B91C1C"];
    public static string AvatarColor(long id) => AvatarColors[(int)(Math.Abs(id) % AvatarColors.Length)];

    /// <summary>How much board there is round what's drawn.</summary>
    const double Margin = 32;
    /// <summary>The largest picture of an image part embedded; a bigger one is drawn as its placeholder.</summary>
    public const int MaxImageBytes = 12 * 1024 * 1024;

    /// <summary>What a picture of one section shows (as cowork_board_read's section rule): the section, what it holds, and the arrows to or from
    /// them.</summary>
    public static Func<WhiteboardPart, bool> InSection(IReadOnlyList<WhiteboardPart> board, string section)
    {
        var held = board.Where(p => p.Id == section || p.Section == section).Select(p => p.Id).ToHashSet();
        return p => held.Contains(p.Id) || p.Kind == "arrow" && (p.From is { } f && held.Contains(f) || p.To is { } t && held.Contains(t));
    }

    /// <summary>
    /// The board, or only <paramref name="section"/> (what <see cref="InSection"/> shows), as a standalone SVG, one board pixel to a unit, fitted
    /// round what it shows with a margin (a section's name above it included).
    /// </summary>
    /// <param name="nameOf">Who a member is, as a sticky names its maker (a first name, an agent's handle), or null.</param>
    /// <param name="imageOf">An image part's picture, or null to draw a placeholder with its name.</param>
    public static string Svg(IReadOnlyList<WhiteboardPart> board, string? section, Func<long, string?> nameOf, Func<WhiteboardPart, BoardImage?> imageOf)
    {
        var byId = new Dictionary<string, WhiteboardPart>();
        foreach (var p in board) byId.TryAdd(p.Id, p);
        var shown = section is null ? board : board.Where(InSection(board, section)).ToList();
        var bounds = shown.Select(p => Bounds(p, byId)).OfType<BoardRect>().ToList();
        var box = bounds.Count == 0 ? new BoardRect(0, 0, 480, 240) : BoardRect.Around(bounds).Grow(Margin);
        box = box with { Y = box.Y - 14, H = box.H + 14 };     // room for the ids over the parts at the top
        double x0 = Math.Floor(box.X), y0 = Math.Floor(box.Y), w = Math.Ceiling(box.Right - x0), h = Math.Ceiling(box.Bottom - y0);

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(w)}\" height=\"{N(h)}\" viewBox=\"{N(x0)} {N(y0)} {N(w)} {N(h)}\" font-family=\"Inter\">\n");
        sb.Append("<defs><pattern id=\"dots\" width=\"28\" height=\"28\" patternUnits=\"userSpaceOnUse\">")
          .Append($"<circle cx=\"1.5\" cy=\"1.5\" r=\"1.3\" fill=\"{Line}\" fill-opacity=\"{DotOpacity}\"/></pattern></defs>\n");
        sb.Append($"<rect x=\"{N(x0)}\" y=\"{N(y0)}\" width=\"{N(w)}\" height=\"{N(h)}\" fill=\"{Board}\"/>\n");
        sb.Append($"<rect x=\"{N(x0)}\" y=\"{N(y0)}\" width=\"{N(w)}\" height=\"{N(h)}\" fill=\"url(#dots)\"/>\n");
        if (shown.Count == 0)
            sb.Append($"<text x=\"{N(x0 + w / 2)}\" y=\"{N(y0 + h / 2 + 5)}\" font-size=\"14\" text-anchor=\"middle\" fill=\"{Muted}\">An empty board</text>\n");
        foreach (var p in shown) Draw(sb, p, byId, nameOf, imageOf);
        // the ids last, over everything, so none is hidden
        foreach (var p in shown) IdTag(sb, p, byId);
        sb.Append("</svg>\n");
        return sb.ToString();
    }

    /// <summary>The SVG as a PNG, drawn with no browser: scaled so its longer side is at most <paramref name="maxSide"/>, and a small board
    /// up to twice its size.</summary>
    public static BoardPng Png(string svg, int maxSide = 1600)
    {
        using var sk = new SKSvg();
        sk.Settings.TypefaceProviders = [BoardFonts.Provider];
        var picture = sk.FromSvg(svg) ?? throw new ArgumentException("That isn't an SVG this can draw.", nameof(svg));
        var r = picture.CullRect;
        var scale = Math.Min(maxSide / Math.Max(Math.Max(r.Width, r.Height), 1f), 2f);
        int w = Math.Max(1, (int)Math.Round(r.Width * scale)), h = Math.Max(1, (int)Math.Round(r.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException($"Couldn't make a {w}×{h} picture.");
        var canvas = surface.Canvas;
        canvas.Clear(SKColor.Parse(Board));
        canvas.Scale(scale);
        canvas.Translate(-r.Left, -r.Top);
        canvas.DrawPicture(picture);
        canvas.Flush();
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new BoardPng(data.ToArray(), w, h);
    }

    // ---- the parts ----

    static void Draw(StringBuilder sb, WhiteboardPart p, IReadOnlyDictionary<string, WhiteboardPart> byId, Func<long, string?> nameOf, Func<WhiteboardPart, BoardImage?> imageOf)
    {
        switch (p.Kind)
        {
            case "section":
                sb.Append($"<rect x=\"{N(p.X)}\" y=\"{N(p.Y)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" rx=\"14\" fill=\"{Line}\" fill-opacity=\"{SectionFillOpacity}\" stroke=\"{Line}\" stroke-opacity=\"{SectionLineOpacity}\" stroke-width=\"1.5\"/>\n");
                sb.Append($"<text x=\"{N(p.X + 14)}\" y=\"{N(p.Y - 10)}\" font-size=\"15\" font-weight=\"600\" fill=\"{Ink}\">{Esc(Cut(SectionName(p), 600, 15, Math.Max(p.W - 28, 40)))}</text>\n");
                break;
            case "image": Image(sb, p, imageOf(p)); break;
            case "stroke": Stroke(sb, p); break;
            case "arrow": Arrow(sb, p, byId); break;
            case "shape": Shape(sb, p); break;
            case "sticky": StickyNote(sb, p, nameOf(p.By)); break;
            case "text":
            {
                var lines = (p.Text ?? "").Replace("\r", "").Split('\n').Take(40).ToList();
                var baseline = p.Y + 2 + Baseline(24, 18);
                for (var i = 0; i < lines.Count; i++)
                    if (lines[i].Length > 0)
                        sb.Append($"<text x=\"{N(p.X + 2)}\" y=\"{N(baseline + i * 24)}\" font-size=\"18\" font-weight=\"500\" fill=\"{Ink}\">{Esc(lines[i])}</text>\n");
                break;
            }
        }
    }

    static string SectionName(WhiteboardPart p) => string.IsNullOrWhiteSpace(p.Text) ? "Section" : p.Text.Replace('\n', ' ');

    static void Shape(StringBuilder sb, WhiteboardPart p)
    {
        var look = $"fill=\"{ShapeFill}\" stroke=\"{Line}\" stroke-opacity=\"{ShapeLineOpacity}\" stroke-width=\"1.6\"";
        var (cx, cy) = (p.X + p.W / 2, p.Y + p.H / 2);
        sb.Append(p.Shape switch
        {
            "diamond" => $"<path d=\"M{N(cx)} {N(p.Y)}L{N(p.X + p.W)} {N(cy)}L{N(cx)} {N(p.Y + p.H)}L{N(p.X)} {N(cy)}Z\" {look} stroke-linejoin=\"round\"/>\n",
            "ellipse" => $"<ellipse cx=\"{N(cx)}\" cy=\"{N(cy)}\" rx=\"{N(p.W / 2)}\" ry=\"{N(p.H / 2)}\" {look}/>\n",
            _ => $"<rect x=\"{N(p.X)}\" y=\"{N(p.Y)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" rx=\"{N(p.Shape == "pill" ? p.H / 2 : 10)}\" {look}/>\n",
        });
        // 14px/1.3, weight 500, in the middle, 4px 8px in from the edge
        const double size = 14, lh = 14 * 1.3;
        var lines = Wrap(p.Text, 500, size, p.W - 16, Math.Max(1, (int)Math.Floor((p.H - 8) / lh)));
        var top = cy - lines.Count * lh / 2;
        for (var i = 0; i < lines.Count; i++)
            sb.Append($"<text x=\"{N(cx)}\" y=\"{N(top + i * lh + Baseline(lh, size))}\" font-size=\"14\" font-weight=\"500\" text-anchor=\"middle\" fill=\"{Ink}\">{Esc(lines[i])}</text>\n");
    }

    static void StickyNote(StringBuilder sb, WhiteboardPart p, string? by)
    {
        var tilt = ((p.Id[^1] * 37 % 7) - 3) * 0.6;
        sb.Append($"<g transform=\"rotate({N(tilt)} {N(p.X + p.W / 2)} {N(p.Y + p.H / 2)})\">\n");
        sb.Append($"<rect x=\"{N(p.X + 2)}\" y=\"{N(p.Y + 4)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" rx=\"3\" fill=\"#000000\" fill-opacity=\".18\"/>\n");
        sb.Append($"<rect x=\"{N(p.X)}\" y=\"{N(p.Y)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" rx=\"3\" fill=\"{Sticky.GetValueOrDefault(p.Color ?? "", Sticky["yellow"])}\"/>\n");
        // 13.5px/1.35 from 10px 11px in; its maker's name, 10.5px/600 at .7, at the bottom, 4px under the text
        const double size = 13.5, lh = 13.5 * 1.35, bySize = 10.5, byLh = 10.5 * 1.35;
        var room = p.H - 20 - (by is null ? 0 : byLh + 4);
        var lines = Wrap(p.Text, 400, size, p.W - 22, Math.Max(0, (int)Math.Floor(room / lh)));
        for (var i = 0; i < lines.Count; i++)
            sb.Append($"<text x=\"{N(p.X + 11)}\" y=\"{N(p.Y + 10 + i * lh + Baseline(lh, size))}\" font-size=\"13.5\" fill=\"{StickyInk}\">{Esc(lines[i])}</text>\n");
        if (by is not null)
            sb.Append($"<text x=\"{N(p.X + 11)}\" y=\"{N(p.Y + p.H - 10 - byLh + Baseline(byLh, bySize))}\" font-size=\"10.5\" font-weight=\"600\" fill=\"{StickyInk}\" fill-opacity=\".7\">{Esc(Cut(by, 600, bySize, p.W - 22))}</text>\n");
        sb.Append("</g>\n");
    }

    static void Stroke(StringBuilder sb, WhiteboardPart p)
    {
        var pts = (p.Points ?? []).Select(q => (X: p.X + q.X, Y: p.Y + q.Y)).ToList();
        var color = AvatarColor(p.By);
        if (pts.Count == 0) return;
        if (pts.Count == 1) { sb.Append($"<circle cx=\"{N(pts[0].X)}\" cy=\"{N(pts[0].Y)}\" r=\"1.5\" fill=\"{color}\" fill-opacity=\".92\"/>\n"); return; }
        // a smooth line through the points: a curve to the middle of each pair, with each point as its control
        var d = new StringBuilder($"M{N(pts[0].X)} {N(pts[0].Y)}");
        for (var i = 1; i < pts.Count - 1; i++)
            d.Append($"Q{N(pts[i].X)} {N(pts[i].Y)} {N((pts[i].X + pts[i + 1].X) / 2)} {N((pts[i].Y + pts[i + 1].Y) / 2)}");
        d.Append($"L{N(pts[^1].X)} {N(pts[^1].Y)}");
        sb.Append($"<path d=\"{d}\" fill=\"none\" stroke=\"{color}\" stroke-opacity=\".92\" stroke-width=\"3\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>\n");
    }

    static void Arrow(StringBuilder sb, WhiteboardPart p, IReadOnlyDictionary<string, WhiteboardPart> byId)
    {
        if (ArrowEnds(p, byId) is not { } ends) return;
        var (a, b) = ends;
        sb.Append($"<path d=\"M{N(a.X)} {N(a.Y)}L{N(b.X)} {N(b.Y)}\" fill=\"none\" stroke=\"{Line}\" stroke-opacity=\"{ShapeLineOpacity}\" stroke-width=\"1.8\"/>\n");
        // the web's marker (a 10-unit triangle, 8 stroke widths wide, its tip one unit past the end), drawn as a path
        var len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
        if (len > 0)
        {
            double ux = (b.X - a.X) / len, uy = (b.Y - a.Y) / len, k = 1.44;
            var tip = (X: b.X + ux * k, Y: b.Y + uy * k);
            var back = (X: b.X - ux * 9 * k, Y: b.Y - uy * 9 * k);
            sb.Append($"<path d=\"M{N(tip.X)} {N(tip.Y)}L{N(back.X - uy * 5 * k)} {N(back.Y + ux * 5 * k)}L{N(back.X + uy * 5 * k)} {N(back.Y - ux * 5 * k)}Z\" fill=\"{Line}\" fill-opacity=\"{ShapeLineOpacity}\"/>\n");
        }
        if (string.IsNullOrWhiteSpace(p.Text)) return;
        var (mx, my) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
        var label = Cut(p.Text.Replace('\n', ' '), 400, 12.5, 260);
        var pw = Measure(label, 400, 12.5) + 12;
        sb.Append($"<rect x=\"{N(mx - pw / 2)}\" y=\"{N(my - 11)}\" width=\"{N(pw)}\" height=\"20\" rx=\"6\" fill=\"{Board}\"/>\n");
        sb.Append($"<text x=\"{N(mx)}\" y=\"{N(my + 4)}\" font-size=\"12.5\" text-anchor=\"middle\" fill=\"{Muted}\">{Esc(label)}</text>\n");
    }

    static void Image(StringBuilder sb, WhiteboardPart p, BoardImage? image)
    {
        var type = image is not null && image.Bytes.Length <= MaxImageBytes ? Sniff(image.Bytes) : null;
        var frame = $"<rect x=\"{N(p.X)}\" y=\"{N(p.Y)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" rx=\"4\"";
        if (type is not null)
        {
            sb.Append($"{frame} fill=\"{ShapeFill}\"/>\n");
            sb.Append($"<image x=\"{N(p.X)}\" y=\"{N(p.Y)}\" width=\"{N(p.W)}\" height=\"{N(p.H)}\" preserveAspectRatio=\"xMidYMid meet\" href=\"data:{type};base64,{Convert.ToBase64String(image!.Bytes)}\"/>\n");
            sb.Append($"{frame} fill=\"none\" stroke=\"{Line}\" stroke-opacity=\"{SectionLineOpacity}\" stroke-width=\"1\"/>\n");
            return;
        }
        // no picture to show (not this thread's, redacted, gone, or not one of png, jpeg, gif, webp): a box with the image's name
        sb.Append($"{frame} fill=\"{ShapeFill}\" stroke=\"{Line}\" stroke-opacity=\"{ShapeLineOpacity}\" stroke-width=\"1.2\" stroke-dasharray=\"6 4\"/>\n");
        const double size = 13, lh = 13 * 1.3;
        var lines = Wrap(string.IsNullOrWhiteSpace(p.Text) ? "An image" : p.Text, 500, size, p.W - 16, Math.Max(1, (int)Math.Floor((p.H - 8) / lh)));
        var top = p.Y + p.H / 2 - lines.Count * lh / 2;
        for (var i = 0; i < lines.Count; i++)
            sb.Append($"<text x=\"{N(p.X + p.W / 2)}\" y=\"{N(top + i * lh + Baseline(lh, size))}\" font-size=\"13\" font-weight=\"500\" text-anchor=\"middle\" fill=\"{Muted}\">{Esc(lines[i])}</text>\n");
    }

    /// <summary>The picture's content type from its first bytes (png, jpeg, gif or webp), or null for anything else.</summary>
    public static string? Sniff(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "image/jpeg"
        : b.Length >= 6 && (b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8)) ? "image/gif"
        : b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;

    /// <summary>A part's id, small and muted, at its top-left corner (outside a sticky; after a section's name; beside an arrow's middle).</summary>
    static void IdTag(StringBuilder sb, WhiteboardPart p, IReadOnlyDictionary<string, WhiteboardPart> byId)
    {
        double x, y, w = Measure(p.Id, 600, 10) + 8;
        switch (p.Kind)
        {
            case "section":
                x = p.X + 14 + Measure(Cut(SectionName(p), 600, 15, Math.Max(p.W - 28, 40)), 600, 15) + 8; y = p.Y - 10 - 11;
                break;
            case "arrow":
            {
                if (ArrowEnds(p, byId) is not { } ends) return;
                var (a, b) = ends;
                var (mx, my) = ((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                var label = string.IsNullOrWhiteSpace(p.Text) ? null : Cut(p.Text.Replace('\n', ' '), 400, 12.5, 260);
                // over the middle of a flat arrow (its label's pill, if any), beside the middle of a steep one: never on its head
                var half = label is null ? 0 : (Measure(label, 400, 12.5) + 12) / 2;
                (x, y) = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y) ? (mx - w / 2, my - (label is null ? 4 : 11) - 16) : (mx + Math.Max(half, 3) + 3, my - 7);
                break;
            }
            default: x = p.X; y = p.Y - 17; break;
        }
        sb.Append($"<rect x=\"{N(x)}\" y=\"{N(y)}\" width=\"{N(w)}\" height=\"14\" rx=\"4\" fill=\"{Board}\" fill-opacity=\".85\"/>");
        sb.Append($"<text x=\"{N(x + 4)}\" y=\"{N(y + 10.5)}\" class=\"id\" font-size=\"10\" font-weight=\"600\" fill=\"{Muted}\">{Esc(p.Id)}</text>\n");
    }

    // ---- geometry, as web/src/whiteboard/geometry.ts has it ----

    static (double X, double Y) Centre(WhiteboardPart p) => (p.X + p.W / 2, p.Y + p.H / 2);

    /// <summary>Where a line from a part's middle towards a point leaves its edge (a diamond's and an ellipse's own edge).</summary>
    public static (double X, double Y) EdgePoint(WhiteboardPart p, (double X, double Y) toward)
    {
        var (cx, cy) = Centre(p);
        double dx = toward.X - cx, dy = toward.Y - cy;
        if (dx == 0 && dy == 0) return (cx, cy);
        double a = p.W / 2, b = p.H / 2, t;
        if (p.Kind == "shape" && p.Shape == "diamond") t = 1 / (Math.Abs(dx) / a + Math.Abs(dy) / b);
        else if (p.Kind == "shape" && p.Shape == "ellipse") t = 1 / Math.Sqrt(dx * dx / (a * a) + dy * dy / (b * b));
        else t = Math.Min(dx != 0 ? a / Math.Abs(dx) : double.PositiveInfinity, dy != 0 ? b / Math.Abs(dy) : double.PositiveInfinity);
        return (cx + dx * t, cy + dy * t);
    }

    /// <summary>An arrow's two ends as drawn: each from the edge of the part it follows, towards the other end; or where a free end is. Null
    /// when a part it follows is gone.</summary>
    public static ((double X, double Y) From, (double X, double Y) To)? ArrowEnds(WhiteboardPart arrow, IReadOnlyDictionary<string, WhiteboardPart> byId)
    {
        WhiteboardPart? from = null, to = null;
        if (arrow.From is { } f && !byId.TryGetValue(f, out from) || arrow.To is { } t && !byId.TryGetValue(t, out to)) return null;
        var fromMid = from is not null ? Centre(from) : arrow.FromAt ?? (0, 0);
        var toMid = to is not null ? Centre(to) : arrow.ToAt ?? (0, 0);
        return (from is not null ? EdgePoint(from, toMid) : fromMid, to is not null ? EdgePoint(to, fromMid) : toMid);
    }

    /// <summary>What a part covers in the picture: a section with its name above, an arrow between its ends.</summary>
    static BoardRect? Bounds(WhiteboardPart p, IReadOnlyDictionary<string, WhiteboardPart> byId)
    {
        if (p.Kind == "section") return new BoardRect(p.X, p.Y - BoardGeometry.SectionLabel, p.W, p.H + BoardGeometry.SectionLabel);
        if (p.Kind != "arrow") return BoardGeometry.Rect(p);
        if (ArrowEnds(p, byId) is not { } ends) return null;
        var (a, b) = ends;
        var x = Math.Min(a.X, b.X); var y = Math.Min(a.Y, b.Y);
        return new BoardRect(x, y, Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    // ---- text ----

    /// <summary>
    /// Text as lines that fit <paramref name="width"/> in Inter at this weight and size (broken at spaces, a word too long for a line broken
    /// anywhere, as the web's overflow-wrap: anywhere), at most <paramref name="maxLines"/>; what doesn't fit is cut with "…".
    /// </summary>
    public static List<string> Wrap(string? text, int weight, double size, double width, int maxLines)
    {
        var lines = new List<string>();
        if (string.IsNullOrEmpty(text) || maxLines <= 0) return lines;
        width = Math.Max(width, size);
        using var font = Font(weight, size);
        bool Fits(string s) => font.MeasureText(s) <= width;
        var cut = false;
        foreach (var para in (text.Length > 2000 ? text[..2000] : text).Replace("\r", "").Split('\n'))
        {
            var line = "";
            foreach (var word in para.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var with = line.Length == 0 ? word : line + " " + word;
                if (Fits(with)) { line = with; continue; }
                if (line.Length > 0) lines.Add(line);
                line = word;
                while (!Fits(line) && line.Length > 1)
                {
                    var n = line.Length - 1;
                    while (n > 1 && !Fits(line[..n])) n--;
                    if (char.IsHighSurrogate(line[n - 1]) && n > 1) n--;
                    lines.Add(line[..n]);
                    line = line[n..];
                }
            }
            lines.Add(line);
            if (lines.Count > maxLines) { cut = true; break; }
        }
        if (lines.Count > maxLines) { cut = true; lines.RemoveRange(maxLines, lines.Count - maxLines); }
        if (cut) lines[^1] = Ellipsis(lines[^1], Fits);
        return lines;
    }

    /// <summary>One line of text, cut with "…" when it doesn't fit <paramref name="width"/>.</summary>
    static string Cut(string text, int weight, double size, double width)
    {
        using var font = Font(weight, size);
        return font.MeasureText(text) <= width ? text : Ellipsis(text, s => font.MeasureText(s) <= width);
    }

    static string Ellipsis(string line, Func<string, bool> fits)
    {
        var s = line.TrimEnd();
        while (s.Length > 0 && !fits(s + "…")) s = s[..^(s.Length > 1 && char.IsLowSurrogate(s[^1]) ? 2 : 1)];
        return s.TrimEnd() + "…";
    }

    static double Measure(string s, int weight, double size)
    {
        using var font = Font(weight, size);
        return font.MeasureText(s);
    }

    static SKFont Font(int weight, double size) => new(BoardFonts.Face(weight), (float)size);

    /// <summary>Where a line's baseline sits under the top of its line box (CSS: half the leading, then the font's ascent).</summary>
    static double Baseline(double lineHeight, double size) => (lineHeight - (BoardFonts.Ascent + BoardFonts.Descent) * size) / 2 + BoardFonts.Ascent * size;

    static string N(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Text for XML: its five special characters escaped, and what XML can't hold (control characters, a lone surrogate) left out.</summary>
    public static string Esc(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && XmlConvert.IsXmlSurrogatePair(s[i + 1], c)) { sb.Append(c).Append(s[++i]); continue; }
            if (!XmlConvert.IsXmlChar(c) || c is '\n' or '\r' or '\t') { if (c == '\t') sb.Append(' '); continue; }
            sb.Append(c switch { '&' => "&amp;", '<' => "&lt;", '>' => "&gt;", '"' => "&quot;", '\'' => "&apos;", _ => c.ToString() });
        }
        return sb.ToString();
    }
}

/// <summary>Inter (OFL, Canvas/fonts/licenses), the board's font, in the three weights the board uses, read from the server's own assembly: a
/// picture's text never depends on what fonts a machine has.</summary>
static class BoardFonts
{
    static readonly Lazy<IReadOnlyDictionary<int, SKTypeface>> Faces = new(() => new Dictionary<int, SKTypeface>
    {
        [400] = Load("Inter-Regular.ttf"), [500] = Load("Inter-Medium.ttf"), [600] = Load("Inter-SemiBold.ttf"),
    });

    /// <summary>Inter's ascent and descent, in ems (its hhea table: 1984 and 494 of 2048).</summary>
    public const double Ascent = 1984.0 / 2048, Descent = 494.0 / 2048;

    public static SKTypeface Face(int weight) => Faces.Value[weight >= 550 ? 600 : weight >= 450 ? 500 : 400];

    /// <summary>Every family the picture names is Inter, at the nearest of its weights.</summary>
    public static readonly ITypefaceProvider Provider = new InterOnly();

    static SKTypeface Load(string file)
    {
        var name = $"CoWork.Server.BoardFonts.{file}";
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidOperationException($"The board's font {name} isn't in the server.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return SKTypeface.FromData(SKData.CreateCopy(ms.ToArray())) ?? throw new InvalidOperationException($"The board's font {name} doesn't load.");
    }

    sealed class InterOnly : ITypefaceProvider
    {
        public SKTypeface? FromFamilyName(string fontFamily, SKFontStyleWeight weight, SKFontStyleWidth width, SKFontStyleSlant slant) => Face((int)weight);
    }
}
