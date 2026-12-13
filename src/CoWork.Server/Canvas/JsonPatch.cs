using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>A JSON Patch (RFC 6902) that can't be applied: its shape is wrong, or a path it names isn't there. The message says which, in
/// words the caller (a person's frame, an agent) can act on.</summary>
public sealed class JsonPatchException(string message) : Exception(message);

/// <summary>
/// JSON Patch (RFC 6902) on <see cref="JsonNode"/>: how a canvas's state changes (Change canvas state). The six operations (add, remove, replace,
/// move, copy, test) with JSON Pointers (RFC 6901). <see cref="Apply"/> works on a copy, so a patch that fails halfway changes nothing.
/// </summary>
public static class JsonPatch
{
    public const int MaxOperations = 200;

    /// <summary>The document after the patch. Throws <see cref="JsonPatchException"/> if the patch isn't a list of valid operations or one fails.</summary>
    public static JsonNode? Apply(JsonNode? document, JsonNode? patch)
    {
        if (patch is not JsonArray ops) throw new JsonPatchException("A patch is a JSON array of operations, like [{\"op\":\"replace\",\"path\":\"/steps/0/done\",\"value\":true}].");
        if (ops.Count > MaxOperations) throw new JsonPatchException($"A patch has at most {MaxOperations} operations; this one has {ops.Count}.");
        var doc = document?.DeepClone();
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i] is not JsonObject op) throw new JsonPatchException($"Operation {i} isn't an object.");
            var name = (op["op"] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
            var path = Pointer(op, "path", i);
            try
            {
                switch (name)
                {
                    case "add": doc = Add(doc, path, Value(op, i)); break;
                    case "remove": doc = Remove(doc, path, out _); break;
                    case "replace": doc = Remove(doc, path, out _); doc = Add(doc, path, Value(op, i)); break;
                    case "move":
                    {
                        var from = Pointer(op, "from", i);
                        if (path.Length > from.Length && path.AsSpan(0, from.Length).SequenceEqual(from)) throw new JsonPatchException($"can't move {Show(from)} into itself");
                        doc = Remove(doc, from, out var moved); doc = Add(doc, path, moved); break;
                    }
                    case "copy": doc = Add(doc, path, Get(doc, Pointer(op, "from", i))?.DeepClone()); break;
                    case "test":
                        if (!JsonNode.DeepEquals(Get(doc, path), Value(op, i))) throw new JsonPatchException($"{Show(path)} isn't the value the test expects");
                        break;
                    default: throw new JsonPatchException($"\"op\" is add, remove, replace, move, copy or test, not {(name is null ? "missing" : $"\"{name}\"")}");
                }
            }
            catch (JsonPatchException e) when (!e.Message.StartsWith("Operation ", StringComparison.Ordinal)) { throw new JsonPatchException($"Operation {i} ({name ?? "?"} {Show(path)}): {e.Message}."); }
        }
        return doc;
    }

    /// <summary>The tokens of a JSON Pointer ("/steps/0/done" → steps, 0, done), with ~1 and ~0 unescaped.</summary>
    public static string[] Parse(string pointer)
    {
        if (pointer.Length == 0) return [];
        if (pointer[0] != '/') throw new JsonPatchException($"\"{pointer}\" isn't a JSON Pointer: it starts with /");
        return pointer[1..].Split('/').Select(t => t.Replace("~1", "/").Replace("~0", "~")).ToArray();
    }

    /// <summary>The value at a pointer, or null if there's nothing there.</summary>
    public static JsonNode? Find(JsonNode? doc, string pointer)
    {
        try { return Get(doc, Parse(pointer)); } catch (JsonPatchException) { return null; }
    }

    static string Show(string[] path) => path.Length == 0 ? "the whole state" : "/" + string.Join('/', path.Select(t => t.Replace("~", "~0").Replace("/", "~1")));

    static string[] Pointer(JsonObject op, string field, int i) =>
        op[field] is JsonValue v && v.TryGetValue<string>(out var p) ? Parse(p) : throw new JsonPatchException($"Operation {i} has no \"{field}\".");

    static JsonNode? Value(JsonObject op, int i) =>
        op.ContainsKey("value") ? op["value"]?.DeepClone() : throw new JsonPatchException($"Operation {i} has no \"value\".");

    static JsonNode? Get(JsonNode? doc, string[] path)
    {
        var at = doc;
        foreach (var t in path)
            at = at switch
            {
                JsonObject o when o.TryGetPropertyValue(t, out var next) => next,
                JsonArray a when Index(t, a.Count, allowEnd: false) is var i => a[i],
                _ => throw new JsonPatchException($"there's nothing at {Show(path)}"),
            };
        return at;
    }

    static JsonNode? Add(JsonNode? doc, string[] path, JsonNode? value)
    {
        if (path.Length == 0) return value;
        var parent = Get(doc, path[..^1]);
        var last = path[^1];
        switch (parent)
        {
            case JsonObject o: o[last] = value; break;
            case JsonArray a:
                if (last == "-") a.Add(value);
                else a.Insert(Index(last, a.Count, allowEnd: true), value);
                break;
            default: throw new JsonPatchException($"{Show(path[..^1])} isn't an object or an array");
        }
        return doc;
    }

    static JsonNode? Remove(JsonNode? doc, string[] path, out JsonNode? removed)
    {
        if (path.Length == 0) { removed = doc; return null; }
        var parent = Get(doc, path[..^1]);
        var last = path[^1];
        switch (parent)
        {
            case JsonObject o when o.ContainsKey(last): removed = o[last]; o.Remove(last); break;
            case JsonArray a:
                var i = Index(last, a.Count, allowEnd: false);
                removed = a[i]; a.RemoveAt(i); break;
            default: throw new JsonPatchException($"there's nothing at {Show(path)}");
        }
        return doc;
    }

    static int Index(string token, int count, bool allowEnd)
    {
        if (token.Length == 0 || token.Length > 9 || !token.All(char.IsAsciiDigit) || (token.Length > 1 && token[0] == '0'))
            throw new JsonPatchException($"\"{token}\" isn't an index in a list");
        var i = int.Parse(token);
        if (i > count || (!allowEnd && i == count)) throw new JsonPatchException($"the list has {count} items, so there's no item {i}");
        return i;
    }
}
