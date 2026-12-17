using System.Text;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// Lines of text CoWork sends to agents and browsers end in "\n", whichever OS the server runs on. <see cref="StringBuilder.AppendLine()"/>
/// ends them in <see cref="Environment.NewLine"/> ("\r\n" on Windows), so the server doesn't use it (BannedSymbols.txt).
/// </summary>
public static class TextLines
{
    /// <summary>Appends <paramref name="text"/> and "\n".</summary>
    public static StringBuilder Line(this StringBuilder sb, string? text = null) => sb.Append(text).Append('\n');

    /// <summary>
    /// One entry of a list CoWork prints for an agent (a post read with cowork_read_channel, a find of cowork_search), with every line after
    /// its first indented under it. CoWork starts each entry at the margin ("[time] (post 12) Rosa: …", "- #general …"), so text someone
    /// wrote can never start a line there and read as another entry: a reply can't write a line that looks like a post of Rosa's.
    /// Every break a model may read as a new line counts, not only "\n".
    /// </summary>
    public static string Entry(string text) => LineBreak.Replace(text, "\n  ");

    static readonly Regex LineBreak = new(@"\r\n|[\n\r\v\f\u0085\u2028\u2029]", RegexOptions.Compiled);
}
