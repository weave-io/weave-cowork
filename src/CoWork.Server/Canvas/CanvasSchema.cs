using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// The JSON Schema a canvas kind declares for its input and its state, and the check of a value against it. CoWork reads a subset of JSON
/// Schema (2020-12): enough to describe a canvas's input and state, and small enough that every keyword is really checked. A declaration that
/// uses a keyword outside it is refused when it's read (<see cref="Unsupported"/>), so nothing a package declares goes unchecked.
/// <list type="bullet">
/// <item>checked: type, enum, const, properties, required, additionalProperties, items, minItems, maxItems, uniqueItems, minLength, maxLength,
/// pattern, minimum, maximum, $ref to "#/$defs/…" (or "#/definitions/…")</item>
/// <item>read as notes: $schema, $id, $comment, $defs, definitions, title, description, default, examples</item>
/// </list>
/// </summary>
public static class CanvasSchema
{
    static readonly HashSet<string> Checked = ["type", "enum", "const", "properties", "required", "additionalProperties", "items", "minItems", "maxItems",
        "uniqueItems", "minLength", "maxLength", "pattern", "minimum", "maximum", "$ref"];
    static readonly HashSet<string> Notes = ["$schema", "$id", "$comment", "$defs", "definitions", "title", "description", "default", "examples"];
    static readonly HashSet<string> Types = ["object", "array", "string", "number", "integer", "boolean", "null"];
    const int MaxDepth = 64;

    /// <summary>What in a schema CoWork can't check (a keyword outside the subset, a $ref it can't follow, a type it doesn't know), as words; empty
    /// when it can check all of it.</summary>
    public static IReadOnlyList<string> Unsupported(JsonNode? schema)
    {
        var found = new List<string>();
        void Walk(JsonNode? s, string at, int depth)
        {
            if (depth > MaxDepth) { found.Add($"{at}: nested too deeply"); return; }
            if (s is JsonValue b && b.TryGetValue<bool>(out _)) return;
            if (s is not JsonObject o) { found.Add($"{At(at)}: a schema is an object"); return; }
            foreach (var (key, value) in o)
            {
                if (Notes.Contains(key)) continue;
                if (!Checked.Contains(key)) { found.Add($"{At(at)}: \"{key}\" isn't checked by CoWork"); continue; }
                switch (key)
                {
                    case "type":
                        var types = value is JsonArray arr ? arr.Select(t => (string?)t).ToList() : [(value as JsonValue)?.TryGetValue<string>(out var t1) == true ? t1 : null];
                        foreach (var t in types) if (t is null || !Types.Contains(t)) found.Add($"{At(at)}: \"type\" {value?.ToJsonString()} isn't a JSON type");
                        break;
                    case "properties":
                        if (value is not JsonObject props) found.Add($"{At(at)}: \"properties\" is an object");
                        else foreach (var (name, sub) in props) Walk(sub, $"{at}/properties/{name}", depth + 1);
                        break;
                    case "items" or "additionalProperties": Walk(value, $"{at}/{key}", depth + 1); break;
                    case "$ref":
                        if (value is not JsonValue r || !r.TryGetValue<string>(out var re) || !(re.StartsWith("#/$defs/") || re.StartsWith("#/definitions/")))
                            found.Add($"{At(at)}: \"$ref\" points into the same schema's \"$defs\"");
                        break;
                    case "pattern":
                        try { _ = new Regex((string)value!, RegexOptions.None, TimeSpan.FromMilliseconds(50)); }
                        catch { found.Add($"{At(at)}: \"pattern\" isn't a regular expression"); }
                        break;
                }
            }
            foreach (var defs in new[] { "$defs", "definitions" })
                if (o[defs] is JsonObject d) foreach (var (name, sub) in d) Walk(sub, $"{at}/{defs}/{name}", depth + 1);
        }
        Walk(schema, "", 0);
        return found;
    }

    /// <summary>Whether <paramref name="value"/> matches <paramref name="schema"/>: null when it does, else the first place it doesn't, in words
    /// ("/steps/2/text: at most 300 characters").</summary>
    public static string? Check(JsonNode? schema, JsonNode? value) => Check(schema, value, "", schema, 0);

    static string At(string path) => path.Length == 0 ? "the value" : path;

    static string? Check(JsonNode? s, JsonNode? v, string path, JsonNode? root, int depth)
    {
        if (depth > MaxDepth) return $"{At(path)}: nested too deeply";
        if (s is JsonValue b && b.TryGetValue<bool>(out var allow)) return allow ? null : $"{At(path)}: nothing is allowed here";
        if (s is not JsonObject o) return null;
        if (o["$ref"] is JsonValue r && r.TryGetValue<string>(out var re))
        {
            var target = JsonPatch.Find(root, re[1..]);
            if (target is null) return $"{At(path)}: the schema's {re} isn't there";
            if (Check(target, v, path, root, depth + 1) is { } bad) return bad;
        }
        if (o["type"] is { } type)
        {
            var types = type is JsonArray arr ? arr.Select(t => (string?)t).ToList() : [(string?)type];
            if (!types.Any(t => IsType(v, t))) return $"{At(path)}: should be {string.Join(" or ", types.Select(Words))}";
        }
        if (o.ContainsKey("const") && !JsonNode.DeepEquals(o["const"], v)) return $"{At(path)}: should be {o["const"]?.ToJsonString() ?? "null"}";
        if (o["enum"] is JsonArray e && !e.Any(x => JsonNode.DeepEquals(x, v)))
            return $"{At(path)}: should be one of {string.Join(", ", e.Select(x => x?.ToJsonString() ?? "null"))}";

        switch (v)
        {
            case JsonObject obj:
            {
                var props = o["properties"] as JsonObject;
                if (o["required"] is JsonArray req)
                    foreach (var name in req.Select(x => (string?)x))
                        if (name is not null && !obj.ContainsKey(name)) return $"{At(path)}: needs \"{name}\"";
                foreach (var (name, child) in obj)
                {
                    var sub = props?[name];
                    if (sub is null && props?.ContainsKey(name) != true)
                    {
                        if (o["additionalProperties"] is not { } extra) continue;
                        sub = extra;
                        if (extra is JsonValue ev && ev.TryGetValue<bool>(out var ok) && !ok) return $"{At(path)}: has \"{name}\", which isn't one of its fields";
                    }
                    if (Check(sub, child, $"{path}/{name}", root, depth + 1) is { } bad) return bad;
                }
                break;
            }
            case JsonArray list:
            {
                if (Int(o, "minItems") is { } min && list.Count < min) return $"{At(path)}: at least {Count(min, "item")}";
                if (Int(o, "maxItems") is { } max && list.Count > max) return $"{At(path)}: at most {Count(max, "item")}";
                if (o["uniqueItems"] is JsonValue u && u.TryGetValue<bool>(out var unique) && unique)
                    for (var i = 0; i < list.Count; i++)
                        for (var j = 0; j < i; j++)
                            if (JsonNode.DeepEquals(list[i], list[j])) return $"{At(path)}: item {i} is the same as item {j}";
                if (o["items"] is { } items)
                    for (var i = 0; i < list.Count; i++)
                        if (Check(items, list[i], $"{path}/{i}", root, depth + 1) is { } bad) return bad;
                break;
            }
            case JsonValue val when val.TryGetValue<string>(out var str):
            {
                var length = new System.Globalization.StringInfo(str).LengthInTextElements;
                if (Int(o, "minLength") is { } min && length < min) return $"{At(path)}: at least {Count(min, "character")}";
                if (Int(o, "maxLength") is { } max && length > max) return $"{At(path)}: at most {Count(max, "character")}";
                if (o["pattern"] is JsonValue p && p.TryGetValue<string>(out var pattern))
                {
                    try { if (!Regex.IsMatch(str, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(50))) return $"{At(path)}: should match {pattern}"; }
                    catch (RegexMatchTimeoutException) { return $"{At(path)}: took too long to match {pattern}"; }
                }
                break;
            }
            case JsonValue num when Number(num) is { } n:
            {
                if (Number(o["minimum"]) is { } min && n < min) return $"{At(path)}: at least {min}";
                if (Number(o["maximum"]) is { } max && n > max) return $"{At(path)}: at most {max}";
                break;
            }
        }
        return null;
    }

    static string Count(int n, string what) => $"{n} {what}{(n == 1 ? "" : "s")}";

    static int? Int(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : Number(o[key]) is { } d ? (int)d : null;

    static double? Number(JsonNode? n) =>
        n is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.Number ? double.Parse(v.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture) : null;

    static bool IsType(JsonNode? v, string? type) => type switch
    {
        "null" => v is null,
        "object" => v is JsonObject,
        "array" => v is JsonArray,
        "string" => v is JsonValue s && s.GetValueKind() == System.Text.Json.JsonValueKind.String,
        "boolean" => v is JsonValue b && b.GetValueKind() is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False,
        "number" => Number(v) is not null,
        "integer" => Number(v) is { } d && Math.Floor(d) == d,
        _ => false,
    };

    static string Words(string? type) => type switch { "object" => "an object", "array" => "a list", "integer" => "an integer", "null" => "null", _ => $"a {type}" };
}
