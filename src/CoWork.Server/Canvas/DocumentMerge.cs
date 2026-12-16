namespace CoWork.Server;

/// <summary>One change between two versions of a text, by lines: the lines <see cref="Start"/> to <see cref="End"/> (end exclusive) of the old
/// one became <see cref="Lines"/>.</summary>
public sealed record LineHunk(int Start, int End, IReadOnlyList<string> Lines);

/// <summary>
/// Bringing in a change made outside (writing together, slice 2): what changed in the source between the text a document last had from it and
/// its text now, by lines, made again in the document as it is now. Each change is named by its lines and the lines around them (as an agent's
/// change is, <see cref="QuotedChange"/>), so it lands where those lines are now, whatever was written meanwhile; one whose lines were changed
/// here too doesn't land, and is counted.
/// </summary>
public static class DocumentMerge
{
    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    /// <summary>The hunks that turn <paramref name="was"/> into <paramref name="now"/> (a longest common subsequence of lines).</summary>
    public static IReadOnlyList<LineHunk> Diff(string was, string now)
    {
        var a = Lines(was); var b = Lines(now);
        var n = a.Length; var m = b.Length;
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var hunks = new List<LineHunk>();
        int x = 0, y = 0;
        while (x < n || y < m)
        {
            if (x < n && y < m && a[x] == b[y]) { x++; y++; continue; }
            var (sx, sy) = (x, y);
            while ((x < n || y < m) && !(x < n && y < m && a[x] == b[y]))
            {
                if (y < m && (x == n || lcs[x, y + 1] >= lcs[x + 1, y])) y++;
                else x++;
            }
            hunks.Add(new LineHunk(sx, x, b[sy..y]));
        }
        return hunks;
    }

    /// <summary>The hunks as changes named by their lines and the lines around them, last first (so each still names the text it was diffed
    /// against when the ones after it have landed).</summary>
    public static IReadOnlyList<QuotedChange> Changes(string was, string now)
    {
        var a = Lines(was);
        var changes = new List<QuotedChange>();
        foreach (var h in Diff(was, now).Reverse())
        {
            var before = h.Start > 0 ? a[h.Start - 1] : null;
            var after = h.End < a.Length ? a[h.End] : null;
            var lines = string.Join("\n", h.Lines);
            if (h.End > h.Start)
                changes.Add(new QuotedChange(string.Join("\n", a[h.Start..h.End]), lines, Blank(before), Blank(after)));
            else if ((h.Start == 0 ? -1 : Array.FindLastIndex(a, h.Start - 1, h.Start, l => !string.IsNullOrWhiteSpace(l))) is var k and >= 0)
            {
                // lines added after a line: that line (and the blank ones after it), then the new ones
                var anchor = string.Join("\n", a[k..h.Start]);
                changes.Add(new QuotedChange(anchor, anchor + "\n" + lines, k > 0 ? Blank(a[k - 1]) : null, Blank(after)));
            }
            else if (Array.FindIndex(a, h.End, l => !string.IsNullOrWhiteSpace(l)) is var f and >= 0)
            {
                // lines added at the start: the new ones, then the first line (and the blank ones before it)
                var anchor = string.Join("\n", a[h.End..(f + 1)]);
                changes.Add(new QuotedChange(anchor, lines + "\n" + anchor, null, f + 1 < a.Length ? Blank(a[f + 1]) : null));
            }
        }
        return changes;
    }

    static string? Blank(string? line) => string.IsNullOrWhiteSpace(line) ? null : line;
}
