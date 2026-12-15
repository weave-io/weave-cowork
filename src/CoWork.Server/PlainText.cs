using System.Text;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// What a post reads as once its markdown is shown (Conversation): the words without the marks that format them. A post is GitHub-flavoured
/// markdown (web/src/render.ts), so "**checkout-app** `7b41e0d`" shows as "checkout-app 7b41e0d"; where a post's words stand in for something
/// that isn't rendered as markdown, such as a thread's title, they're taken from here. Code keeps its text as written, and an escaped mark
/// ("\*") is the mark itself.
/// </summary>
public static class PlainText
{
    static readonly Regex Fence = new(@"^\s{0,3}(```|~~~)", RegexOptions.Compiled);
    static readonly Regex Rule = new(@"^\s{0,3}(?:(?:[-*_]\s*){3,}|=+\s*)$", RegexOptions.Compiled);
    // what opens a line: quotes, a heading's #s, list markers and a task's box, in any mix ("> - [ ] …")
    static readonly Regex LineStart = new(@"^\s*(?:>\s*|#{1,6}(?:\s+|$)|[-*+]\s+(?:\[[ xX]\]\s+)?|\d{1,9}[.)]\s+(?:\[[ xX]\]\s+)?)+", RegexOptions.Compiled);
    static readonly Regex CodeSpan = new(@"(?<!`)(`+)(?!`)(.+?)(?<!`)\1(?!`)", RegexOptions.Compiled);
    static readonly Regex Escaped = new(@"\\([!-/:-@\[-`{-~])", RegexOptions.Compiled);
    static readonly Regex Image = new(@"!\[([^\]]*)\]\([^)]*\)", RegexOptions.Compiled);
    static readonly Regex Link = new(@"\[([^\]]+)\]\([^)]*\)", RegexOptions.Compiled);
    static readonly Regex AutoLink = new(@"<((?:https?|mailto):[^>\s]+)>", RegexOptions.Compiled);
    // emphasis hugs its words: "2 * 3 * 4" is arithmetic, and underscores inside a word ("refund_total_cents") are part of it
    static readonly Regex[] Marks =
    [
        new(@"\*\*(?=\S)(.+?)(?<=\S)\*\*", RegexOptions.Compiled),
        new(@"(?<![\p{L}\p{N}_])__(?=\S)(.+?)(?<=\S)__(?![\p{L}\p{N}_])", RegexOptions.Compiled),
        new(@"~~(?=\S)(.+?)(?<=\S)~~", RegexOptions.Compiled),
        new(@"\*(?=\S)(.+?)(?<=\S)\*", RegexOptions.Compiled),
        new(@"(?<![\p{L}\p{N}_])_(?=\S)(.+?)(?<=\S)_(?![\p{L}\p{N}_])", RegexOptions.Compiled),
    ];

    /// <summary>The text of <paramref name="markdown"/> as it reads once shown, line by line.</summary>
    public static string OfMarkdown(string markdown)
    {
        var lines = new List<string>();
        var inFence = false;
        foreach (var line in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            if (Fence.IsMatch(line)) { inFence = !inFence; continue; }
            if (inFence) lines.Add(line);
            else if (!Rule.IsMatch(line)) lines.Add(Inline(LineStart.Replace(line, "").TrimEnd('\\')));
        }
        return string.Join("\n", lines);
    }

    /// <summary>One line's inline marks gone; a code span's text stays as it is.</summary>
    static string Inline(string line)
    {
        var text = new StringBuilder();
        var at = 0;
        foreach (Match code in CodeSpan.Matches(line))
        {
            text.Append(Unmarked(line[at..code.Index])).Append(code.Groups[2].Value.Trim());
            at = code.Index + code.Length;
        }
        return text.Append(Unmarked(line[at..])).ToString();
    }

    static string Unmarked(string text)
    {
        // an escaped mark is set aside first (as a private-use character), so nothing below takes it for a mark
        text = Escaped.Replace(text, m => ((char)(0xE000 + m.Groups[1].Value[0])).ToString());
        text = AutoLink.Replace(Link.Replace(Image.Replace(text, "$1"), "$1"), "$1");
        foreach (var mark in Marks)
            for (var before = ""; before != text;) { before = text; text = mark.Replace(text, "$1"); }
        return Regex.Replace(text, "[\uE021-\uE07E]", m => ((char)(m.Value[0] - 0xE000)).ToString());
    }
}
