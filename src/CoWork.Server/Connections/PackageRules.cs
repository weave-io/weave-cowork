using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// A connection package's rules, applied to one tool call or result (what <c>LinearTool.cs</c> did for Linear, made general). Everything comes
/// from the package's connection.json, so nothing here names a service:
/// <list type="bullet">
/// <item><b>named</b>: which arguments name a resource, as written or through a pattern (LUM from LUM-142). An argument a pattern doesn't
/// match (an issue by its internal id) makes the call unclear: CoWork can't tell which resource it is in.</item>
/// <item><b>writes</b>: a call writes unless its tool says <c>readOnlyHint</c>; a tool that says nothing does what <c>writes.unknown</c> says.</item>
/// <item><b>whoAsked</b>: the argument people read that gets the line saying who asked (a comment's body; a new issue's description).</item>
/// <item><b>words</b>: what a call would do and did, for asks and the thread's rows.</item>
/// <item><b>inResults</b>, <b>inText</b>: how a result's objects, or its plain text, name a resource, so what the task can't read is left out.</item>
/// </list>
/// </summary>
public sealed class PackageRules(ConnectionPackage package)
{
    PackageResource R => package.Resource;

    static string? Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s.Trim() : null;

    static string? Caught(Regex pattern, string value)
    {
        try { return pattern.Match(value) is { Success: true } m && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null; }
        catch (RegexMatchTimeoutException) { return null; }
    }

    public ToolCallScope Scope(ToolCall call)
    {
        var named = new List<string>(); var unclear = false; var lookups = new List<(string, PackageLookup)>();
        foreach (var rule in R.Named.Where(r => r.Tools is null || r.Tools.Contains(call.Tool)))
            foreach (var arg in rule.Arguments)
            {
                IEnumerable<string> values = Str(call.Arguments, arg) is { } one ? [one]
                    : call.Arguments[arg] is JsonArray list ? list.Select(v => v is JsonValue j && j.TryGetValue<string>(out var s) ? s.Trim() : "").Where(s => s.Length > 0) : [];
                foreach (var value in values)
                {
                    if (rule.Lookup is { } lookup) { if (!lookups.Contains((value, lookup))) lookups.Add((value, lookup)); }
                    else if (rule.Pattern is null) named.Add(value);
                    else if (Caught(rule.Pattern, value) is { } caught) named.Add(caught);
                    else unclear = true;
                }
            }
        var writes = call.ReadOnlyHint is { } readOnly ? !readOnly : package.UnknownWrites;
        return new ToolCallScope(named.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), writes, unclear, Lookups: lookups.Count == 0 ? null : lookups);
    }

    /// <summary>The resource a name means among <paramref name="reach"/>, by what the package says a name may match, in its order.</summary>
    public Resource? Resolve(string named, IReadOnlyList<Resource> reach)
    {
        foreach (var by in R.MatchedBy)
        {
            var found = by switch
            {
                "id" => reach.FirstOrDefault(r => r.Id == named),
                "key" => reach.FirstOrDefault(r => r.Key is not null && string.Equals(r.Key, named, StringComparison.OrdinalIgnoreCase)),
                _ => reach.FirstOrDefault(r => string.Equals(r.Name, named, StringComparison.OrdinalIgnoreCase)),
            };
            if (found is not null) return found;
        }
        return null;
    }

    public JsonObject Attribute(ToolCall call, string line)
    {
        var args = (JsonObject)call.Arguments.DeepClone();
        if (!package.WhoAsked.TryGetValue(call.Tool, out var w)) return args;
        var text = Str(args, w.Into);
        if (text is null && w.Editing is not null && Str(args, w.Editing) is not null) return args;      // a change that leaves the text alone
        args[w.Into] = string.IsNullOrWhiteSpace(text) ? line : text.TrimEnd().EndsWith(line, StringComparison.Ordinal) ? text : text.TrimEnd() + "\n\n" + line;
        return args;
    }

    public string? Text(ToolCall call) => package.WhoAsked.TryGetValue(call.Tool, out var w) ? Str(call.Arguments, w.Into) : null;

    public string Describe(ToolCall call) => Words(call, past: false);
    public string Done(ToolCall call) => Words(call, past: true);

    static readonly Regex Placeholder = new(@"\{([A-Za-z0-9_]+)\}", RegexOptions.Compiled);

    string Words(ToolCall call, bool past)
    {
        if (package.Words.TryGetValue(call.Tool, out var words))
            foreach (var (now, then) in words.Choices)
            {
                var text = past ? then : now;
                if (Placeholder.Matches(text).All(m => Str(call.Arguments, m.Groups[1].Value) is not null))
                    return Placeholder.Replace(text, m => Str(call.Arguments, m.Groups[1].Value)!);
            }
        return past ? $"Used {call.Tool}" : $"use {call.Tool}";
    }

    public FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead)
    {
        JsonNode? json = null;
        try { json = JsonNode.Parse(text); } catch (JsonException) { }
        // not JSON: CoWork can't take parts out, so a result that names something in a resource the task can't read is refused whole
        if (json is null)
        {
            if (R.InText is null) return new FilteredResult(text, 0, []);
            IEnumerable<Match> matches;
            try { matches = R.InText.Matches(text).ToList(); } catch (RegexMatchTimeoutException) { matches = []; }
            var refused = matches.Select(m => Resolve(m.Groups[1].Value, reach)).OfType<Resource>().Where(r => !mayRead(r.Id)).Select(r => r.Id).Distinct().ToList();
            return new FilteredResult(text, 0, refused);
        }
        if (json is JsonObject root && ResourceOf(root, reach) is { } own && !mayRead(own.Id)) return new FilteredResult(text, 0, [own.Id]);
        var leftOut = 0;
        void Walk(JsonNode? node)
        {
            switch (node)
            {
                case JsonArray list:
                    for (var i = list.Count - 1; i >= 0; i--)
                        if (list[i] is JsonObject item && ResourceOf(item, reach) is { } r && !mayRead(r.Id)) { list.RemoveAt(i); leftOut++; }
                        else Walk(list[i]);
                    break;
                case JsonObject o:
                    foreach (var (_, v) in o.ToList()) Walk(v);
                    break;
            }
        }
        Walk(json);
        return new FilteredResult(leftOut == 0 ? text : json.ToJsonString(), leftOut, []);
    }

    /// <summary>The resource a result's object is in, by the package's rules, in order. A resource it names that the connection doesn't reach
    /// counts as one the task can't read. Null for an object that names none (a team itself, a person, a comment).</summary>
    Resource? ResourceOf(JsonObject o, IReadOnlyList<Resource> reach)
    {
        foreach (var rule in R.InResults)
        {
            foreach (var field in rule.Fields)
            {
                if (Str(o, field) is not { } value) continue;
                var named = rule.Pattern is null ? value : Caught(rule.Pattern, value);
                if (named is null) continue;
                return Resolve(named, reach) ?? new Resource(named, named, null, true, named);
            }
            // an object of the kind the rule is about that names none of its fields: what names no resource, account-wide
            if (rule.AccountWideWhen is { } marker && o.ContainsKey(marker) && R.AccountWide is not null) return Resource.AccountWide;
        }
        return null;
    }

    /// <summary>What a JSON pointer (RFC 6901: /teams/0/id) points at in <paramref name="node"/>, or null.</summary>
    public static JsonNode? At(JsonNode? node, string pointer)
    {
        if (pointer.Length == 0) return node;
        foreach (var part in pointer[1..].Split('/').Select(p => p.Replace("~1", "/").Replace("~0", "~")))
            node = node switch
            {
                JsonObject o => o[part],
                JsonArray a when int.TryParse(part, out var i) && i >= 0 && i < a.Count => a[i],
                _ => null,
            };
        return node;
    }

    /// <summary>A string where <paramref name="pointer"/> points, or null.</summary>
    public static string? StringAt(JsonNode? node, string? pointer) =>
        pointer is null ? null : At(node, pointer) is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToJsonString() : null;
}
