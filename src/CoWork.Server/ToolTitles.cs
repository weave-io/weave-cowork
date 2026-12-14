using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// How a harness titles a tool call: either by what it acts on ("src/refunds.ts", OpenCode) or as a phrase that starts with its own verb
/// ("Read src/refunds.ts", `Search "refund policy"`, Claude Code). The verb is the capitalised first word, from a known list: a command a
/// harness runs ("grep -n refund src") starts in lowercase and stays as it is. The list is the web app's
/// (web/src/components/threads/tool-verbs.json, embedded here), so the audit and the thread's tool rows say the verb the same way; the rule
/// below is turn.ts's <c>ownVerb</c>, and the two change together.
/// </summary>
public static class ToolTitles
{
    private static readonly HashSet<string> Verbs = Load();
    private static readonly Regex OwnVerbTitle = new(@"\A([A-Z][a-z]+)(?:\s+(.*))?\z", RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>The title's own verb ("Read") and what it acted on ("src/refunds.ts", empty when the title is only the verb), or null when
    /// the title doesn't start with one.</summary>
    public static (string Verb, string What)? OwnVerb(string? title)
    {
        if (title is null) return null;
        var m = OwnVerbTitle.Match(title);
        return m.Success && Verbs.Contains(m.Groups[1].Value) ? (m.Groups[1].Value, m.Groups[2].Value) : null;
    }

    private static HashSet<string> Load()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CoWork.Server.tool-verbs.json")
            ?? throw new InvalidOperationException("tool-verbs.json isn't embedded in the server");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!.Keys.ToHashSet(StringComparer.Ordinal);
    }
}
