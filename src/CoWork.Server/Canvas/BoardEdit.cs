using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using YDotNet.Document;
using Input = YDotNet.Document.Cells.Input;
using JsonObject = System.Text.Json.Nodes.JsonObject;
using YDotNet.Document.Options;

namespace CoWork.Server;

/// <summary>One part's change in a step: the fields that changed, as they were (<see cref="Before"/>) and as they are (<see cref="After"/>); a
/// field missing from one side wasn't there. A part the step added has no <see cref="Before"/>; one it removed has no <see cref="After"/>.</summary>
public sealed record PartChange(string Id, Dictionary<string, object>? Before, Dictionary<string, object>? After)
{
    public JsonObject ToJson() => new()
    {
        ["id"] = Id,
        ["before"] = Before is null ? null : Fields(Before),
        ["after"] = After is null ? null : Fields(After),
    };

    static JsonObject Fields(Dictionary<string, object> f) =>
        new(f.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => KeyValuePair.Create(kv.Key, kv.Value switch
        {
            string s => (JsonNode?)JsonValue.Create(s), long l => JsonValue.Create(l), double d => JsonValue.Create(d), _ => null,
        })));

    public static PartChange FromJson(JsonElement e) => new(e.GetProperty("id").GetString()!, Fields(e, "before"), Fields(e, "after"));

    static Dictionary<string, object>? Fields(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var o) || o.ValueKind != JsonValueKind.Object) return null;
        var f = new Dictionary<string, object>();
        foreach (var p in o.EnumerateObject())
            f[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()!
                : p.Value.TryGetInt64(out var l) ? l : p.Value.GetDouble();
        return f;
    }
}

/// <summary>
/// A whiteboard being changed on the server (an agent's step, or taking one back): a working copy of its parts' plain fields, changed by the
/// layout's own rules (web/src/whiteboard/layout.ts: a new part takes the next id by its letter and bumps the board's counter; removing a part
/// removes the arrows that follow it and lets go of what a removed section held), then written as one Yjs update from a client of its own, so
/// who wrote it is whoever the update is recorded for.
/// </summary>
public sealed class BoardEdit
{
    readonly byte[] _state;
    readonly Dictionary<string, Dictionary<string, object>> _before;
    readonly Dictionary<string, object> _boardBefore;
    IReadOnlyList<WhiteboardPart>? _typed;

    public Dictionary<string, Dictionary<string, object>> Parts { get; }
    public Dictionary<string, object> Board { get; }

    public BoardEdit(byte[] state)
    {
        _state = state;
        var (parts, board) = WhiteboardLayout.ReadRaw(state);
        _before = parts.ToDictionary(kv => kv.Key, kv => new Dictionary<string, object>(kv.Value));
        _boardBefore = new Dictionary<string, object>(board);
        Parts = parts;
        Board = board;
    }

    /// <summary>The parts as readers see them now, in drawing order.</summary>
    public IReadOnlyList<WhiteboardPart> Typed => _typed ??= WhiteboardLayout.Read(Parts);
    public WhiteboardPart? Part(string id) => Parts.TryGetValue(id, out var f) ? WhiteboardLayout.PartOf(id, f) : null;

    /// <summary>The highest number given for a letter: the board's counter or the highest id on the board, whichever is higher.</summary>
    public int Highest(char letter)
    {
        var high = Board.TryGetValue(letter.ToString(), out var n) ? Convert.ToInt32(n, CultureInfo.InvariantCulture) : 0;
        foreach (var id in Parts.Keys) if (id[0] == letter) high = Math.Max(high, WhiteboardLayout.NumberOf(id));
        return high;
    }

    /// <summary>Adds a part with the next id for its kind, and returns that id.</summary>
    public string Add(string kind, Dictionary<string, object> fields)
    {
        var letter = WhiteboardLayout.Letter[kind];
        var number = Highest(letter) + 1;
        var id = $"{letter}{number}";
        var f = new Dictionary<string, object> { ["kind"] = kind };
        foreach (var (k, v) in fields) f[k] = Value(k, v);
        Parts[id] = f;
        Board["layout"] = (long)WhiteboardLayout.Version;
        Board[letter.ToString()] = (long)number;
        _typed = null;
        return id;
    }

    /// <summary>Puts a part back under its own id with the fields it had (taking back a step that removed it).</summary>
    public void Restore(string id, Dictionary<string, object> fields)
    {
        Parts[id] = new Dictionary<string, object>(fields);
        _typed = null;
    }

    /// <summary>Changes a field; null takes it away.</summary>
    public void Set(string id, string field, object? value)
    {
        if (!Parts.TryGetValue(id, out var f)) return;
        if (value is null) f.Remove(field); else f[field] = Value(field, value);
        _typed = null;
    }

    public void SetRect(string id, double x, double y, double? w = null, double? h = null)
    {
        Set(id, "x", x); Set(id, "y", y);
        if (w is { } width) Set(id, "w", width);
        if (h is { } height) Set(id, "h", height);
    }

    /// <summary>Removes parts, the arrows that follow them, and lets go of what a removed section held.</summary>
    public void Remove(IEnumerable<string> ids)
    {
        var gone = ids.Where(Parts.ContainsKey).ToHashSet();
        foreach (var (id, f) in Parts)
            if (f.GetValueOrDefault("kind") as string == "arrow" && (f.GetValueOrDefault("from") is string a && gone.Contains(a) || f.GetValueOrDefault("to") is string b && gone.Contains(b)))
                gone.Add(id);
        foreach (var (id, f) in Parts)
            if (!gone.Contains(id) && f.GetValueOrDefault("section") is string s && gone.Contains(s)) f.Remove("section");
        foreach (var id in gone) Parts.Remove(id);
        _typed = null;
    }

    /// <summary>Numbers as the layout keeps them: places and sizes to one decimal; who made it as a whole number.</summary>
    static object Value(string field, object v) => v switch
    {
        double d when field == "by" => (long)d,
        double d => Math.Round(d, 1),
        int i => (long)i,
        _ => v,
    };

    internal static bool Same(object? a, object? b) => a switch
    {
        null => b is null,
        string s => b is string t && s == t,
        _ => b is not (null or string) && Convert.ToDouble(a, CultureInfo.InvariantCulture) == Convert.ToDouble(b, CultureInfo.InvariantCulture),
    };

    /// <summary>What changed since the board was read: each part added, removed or with fields changed (only those fields).</summary>
    public IReadOnlyList<PartChange> Changes()
    {
        var changes = new List<PartChange>();
        foreach (var (id, now) in Parts)
        {
            if (!_before.TryGetValue(id, out var was)) { changes.Add(new PartChange(id, null, new Dictionary<string, object>(now))); continue; }
            var before = new Dictionary<string, object>(); var after = new Dictionary<string, object>();
            foreach (var k in was.Keys.Union(now.Keys))
            {
                var a = was.GetValueOrDefault(k); var b = now.GetValueOrDefault(k);
                if (Same(a, b)) continue;
                if (a is not null) before[k] = a;
                if (b is not null) after[k] = b;
            }
            if (before.Count + after.Count > 0) changes.Add(new PartChange(id, before, after));
        }
        foreach (var (id, was) in _before)
            if (!Parts.ContainsKey(id)) changes.Add(new PartChange(id, new Dictionary<string, object>(was), null));
        return changes.OrderBy(c => Array.IndexOf(WhiteboardLayout.Kinds, (c.After ?? c.Before)?.GetValueOrDefault("kind") as string))
            .ThenBy(c => WhiteboardLayout.NumberOf(c.Id)).ToList();
    }

    /// <summary>The changes as one Yjs update, written by a client nobody has written this board with (the writer's own), or null when nothing
    /// changed.</summary>
    public (byte[] Update, ulong Client)? Write()
    {
        var changes = Changes();
        var boardChanged = Board.Where(kv => !Same(_boardBefore.GetValueOrDefault(kv.Key), kv.Value)).ToList();
        if (changes.Count == 0 && boardChanged.Count == 0) return null;
        var client = DocumentChanges.NewClient(_state);
        using var doc = new Doc(new DocOptions { Id = client });
        using (var tx = doc.WriteTransaction()) if (_state.Length > 0) tx.ApplyV1(_state);
        byte[] vector;
        using (var tx = doc.ReadTransaction()) vector = tx.StateVectorV1();
        var parts = doc.Map(WhiteboardLayout.PartsName);
        var board = doc.Map(WhiteboardLayout.BoardName);
        using (var tx = doc.WriteTransaction())
        {
            foreach (var c in changes)
            {
                if (c.After is null) { parts.Remove(tx, c.Id); continue; }
                if (c.Before is null) { parts.Insert(tx, c.Id, Input.Map(c.After.ToDictionary(kv => kv.Key, kv => ToInput(kv.Value)))); continue; }
                var held = parts.Get(tx, c.Id);
                if (held is null || held.Tag != YDotNet.Document.Cells.OutputTag.Map) continue;
                var m = held.Map;
                foreach (var k in c.Before.Keys.Union(c.After.Keys))
                    if (c.After.TryGetValue(k, out var v)) m.Insert(tx, k, ToInput(v)); else m.Remove(tx, k);
            }
            foreach (var (k, v) in boardChanged) board.Insert(tx, k, ToInput(v));
        }
        using (var tx = doc.ReadTransaction()) return (tx.StateDiffV1(vector), client);
    }

    static Input ToInput(object v) => v switch
    {
        string s => YDotNet.Document.Cells.Input.String(s),
        long l => YDotNet.Document.Cells.Input.Long(l),
        double d => YDotNet.Document.Cells.Input.Double(d),
        _ => YDotNet.Document.Cells.Input.Null(),
    };
}
