using System.Text;

namespace CoWork.Server;

/// <summary>
/// Lines of text CoWork sends to agents and browsers end in "\n", whichever OS the server runs on. <see cref="StringBuilder.AppendLine()"/>
/// ends them in <see cref="Environment.NewLine"/> ("\r\n" on Windows), so the server doesn't use it (BannedSymbols.txt).
/// </summary>
public static class TextLines
{
    /// <summary>Appends <paramref name="text"/> and "\n".</summary>
    public static StringBuilder Line(this StringBuilder sb, string? text = null) => sb.Append(text).Append('\n');
}
