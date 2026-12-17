namespace CoWork.Server;

/// <summary>A rectangle on a board, in board pixels (y grows downwards).</summary>
public readonly record struct BoardRect(double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public (double X, double Y) Centre => (X + W / 2, Y + H / 2);
    public bool Contains((double X, double Y) p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;
    public bool Overlaps(BoardRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
    public BoardRect Grow(double by) => new(X - by, Y - by, W + by * 2, H + by * 2);
    public static BoardRect Around(IEnumerable<BoardRect> rs)
    {
        var list = rs.ToList();
        var x = list.Min(r => r.X); var y = list.Min(r => r.Y);
        return new(x, y, list.Max(r => r.Right) - x, list.Max(r => r.Bottom) - y);
    }
}

/// <summary>
/// The whiteboard's geometry on the server, as web/src/whiteboard/geometry.ts has it: where a part is, which section holds a point (the smallest
/// that does), and what a pen stroke circles or crosses, for board lines ("drawing k1 circles b3").
/// </summary>
public static class BoardGeometry
{
    /// <summary>How far a section's name sits above its area: the name is part of the section.</summary>
    public const double SectionLabel = 28;

    public static BoardRect Rect(WhiteboardPart p) => new(p.X, p.Y, p.W, p.H);

    /// <summary>Whether sections hold this kind (arrows go where their ends go; sections aren't in sections).</summary>
    public static bool HeldBySections(string kind) => kind is not ("section" or "arrow");

    /// <summary>The section that would hold something whose middle is here: the smallest that holds the point, or null.</summary>
    public static WhiteboardPart? SectionAt(IEnumerable<WhiteboardPart> parts, (double X, double Y) pt, string? except = null)
    {
        WhiteboardPart? best = null;
        foreach (var s in parts)
            if (s.Kind == "section" && s.Id != except && Rect(s).Contains(pt) && (best is null || s.W * s.H < best.W * best.H)) best = s;
        return best;
    }

    /// <summary>What a pen stroke circles (a closed stroke around a part's middle) or crosses (an open one through a part), in drawing order.</summary>
    public static (IReadOnlyList<string> Circles, IReadOnlyList<string> Crosses) Marks(WhiteboardPart stroke, IReadOnlyList<WhiteboardPart> board)
    {
        var pts = (stroke.Points ?? []).Select(p => (X: stroke.X + p.X, Y: stroke.Y + p.Y)).ToList();
        if (pts.Count < 2) return ([], []);
        var box = Rect(stroke);
        var closed = Dist(pts[0], pts[^1]) <= Math.Max(24, 0.25 * Math.Sqrt(box.W * box.W + box.H * box.H));
        var circles = new List<string>(); var crosses = new List<string>();
        foreach (var p in board)
        {
            if (p.Kind is "arrow" or "stroke" or "section" || p.Id == stroke.Id) continue;
            var r = Rect(p);
            if (!box.Overlaps(r)) continue;
            if (closed && Inside(pts, r.Centre)) circles.Add(p.Id);
            else if (!closed && Crosses(pts, r)) crosses.Add(p.Id);
        }
        return (circles, crosses);
    }

    static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>Whether a point is inside a closed line (even-odd).</summary>
    static bool Inside(List<(double X, double Y)> poly, (double X, double Y) p)
    {
        var inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if (poly[i].Y > p.Y != poly[j].Y > p.Y && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) inside = !inside;
        return inside;
    }

    /// <summary>Whether an open line passes through a rectangle: a point of it inside, or a segment across it.</summary>
    static bool Crosses(List<(double X, double Y)> line, BoardRect r)
    {
        if (line.Any(r.Contains)) return true;
        (double, double)[] corners = [(r.X, r.Y), (r.Right, r.Y), (r.Right, r.Bottom), (r.X, r.Bottom)];
        for (var i = 1; i < line.Count; i++)
            for (var k = 0; k < 4; k++)
                if (Intersect(line[i - 1], line[i], corners[k], corners[(k + 1) % 4])) return true;
        return false;
    }

    static bool Intersect((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double Cross((double X, double Y) o, (double X, double Y) p, (double X, double Y) q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Cross(c, d, a); var d2 = Cross(c, d, b); var d3 = Cross(a, b, c); var d4 = Cross(a, b, d);
        return (d1 > 0) != (d2 > 0) && (d3 > 0) != (d4 > 0);
    }
}
