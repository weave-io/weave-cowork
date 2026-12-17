using System.Text.Json.Nodes;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Options;
using YDotNet.Document.StickyIndexes;
using YDotNet.Document.Types.XmlElements;
using JsonObject = System.Text.Json.Nodes.JsonObject;

namespace CoWork.Server;

/// <summary>A change to a document as an agent names it: the text to change, quoted exactly (<see cref="Find"/>), with words just before or after
/// it when the quote alone is in the document more than once, and what it becomes (<see cref="Replace"/>). Never an offset: a document changes
/// under the agent while people type.</summary>
public sealed record QuotedChange(string Find, string Replace, string? Before = null, string? After = null)
{
    public const int MaxText = 64 * 1024;

    public static QuotedChange? From(JsonObject args, out string? why)
    {
        why = null;
        var find = (string?)args["find"] ?? "";
        var replace = (string?)args["replace"];
        if (find.Length == 0) { why = "Say which text to change: find, quoted exactly as cowork_doc_read shows it."; return null; }
        if (replace is null) { why = "Say what it becomes: replace (the whole new text for what find quotes)."; return null; }
        if (find.Length > MaxText || replace.Length > MaxText) { why = $"A change quotes and writes at most {MaxText / 1024} KB at a time."; return null; }
        return new(find, replace, (string?)args["before"] is { Length: > 0 } b ? b : null, (string?)args["after"] is { Length: > 0 } a ? a : null);
    }
}

/// <summary>A change made: the Yjs update it is, the client that wrote it, and where it was (a caret's relative position, as Yjs encodes it to
/// JSON, and the heading or line it's under) for the writer's caret.</summary>
public sealed record DocumentChangeMade(byte[] Update, ulong Client, JsonObject? Caret, string Where);

/// <summary>
/// Changes a document's text where a quote names it (writing together: cowork_doc_edit, and accepting a suggestion), as a new Yjs client, so who
/// wrote what says whose change it was. Code is its Y.Text, changed in place. Rich text is changed through its Markdown, the text an agent reads:
/// the quote is found in the Markdown and replaced, the new Markdown read back into blocks, and only the blocks that differ change; one block of
/// plain text whose words changed keeps the rest of its text (and everyone's carets in it).
/// </summary>
public static class DocumentChanges
{
    /// <summary>Where the quote is in <paramref name="text"/>: the one place it occurs with the words given before and after it; or why not.</summary>
    public static (int Index, string? Why) Locate(string text, QuotedChange c)
    {
        var hits = new List<int>();
        for (var i = text.IndexOf(c.Find, StringComparison.Ordinal); i >= 0; i = text.IndexOf(c.Find, i + 1, StringComparison.Ordinal))
        {
            if (c.Before is { } b && !text[..i].TrimEnd().EndsWith(b.Trim(), StringComparison.Ordinal)) continue;
            if (c.After is { } a && !text[(i + c.Find.Length)..].TrimStart().StartsWith(a.Trim(), StringComparison.Ordinal)) continue;
            hits.Add(i);
        }
        return hits.Count switch
        {
            1 => (hits[0], null),
            0 => (-1, c.Before is null && c.After is null
                ? "That text isn't in the document (it may have changed since you read it): read it again with cowork_doc_read and quote it exactly."
                : "That text isn't in the document with those words around it: read it again with cowork_doc_read and quote it exactly."),
            _ => (-1, $"That text is in the document {hits.Count} times: give a few words just before it (before) or after it (after) so it's one."),
        };
    }

    /// <summary>Makes the change on <paramref name="state"/>, as a new client. Throws a <see cref="CanvasRefusedException"/> when the quote doesn't
    /// name one place.</summary>
    public static DocumentChangeMade Apply(byte[] state, string format, QuotedChange change)
    {
        var client = NewClient(state);
        using var doc = new Doc(new DocOptions { Id = client });
        using (var tx = doc.WriteTransaction()) tx.ApplyV1(state);
        byte[] before;
        using (var tx = doc.ReadTransaction()) before = tx.StateVectorV1();
        var (caret, where) = format == "code" ? ChangeCode(doc, change) : ChangeRich(doc, change);
        using (var tx = doc.ReadTransaction()) return new DocumentChangeMade(tx.StateDiffV1(before), client, caret, where);
    }

    /// <summary>A client id nobody has written with in this document.</summary>
    internal static ulong NewClient(byte[] state)
    {
        var used = YjsStateVector.ClientsOf(state).ToHashSet();
        while (true) { var c = (ulong)Random.Shared.NextInt64(1, uint.MaxValue); if (!used.Contains(c)) return c; }
    }

    static (JsonObject?, string) ChangeCode(Doc doc, QuotedChange change)
    {
        var text = doc.Text(DocumentText.CodeName);
        string now;
        using (var tx = doc.ReadTransaction()) now = text.String(tx);
        var (at, why) = Locate(now, change);
        if (why is not null) throw new CanvasRefusedException(400, why);
        // Yjs counts a text's length in UTF-16 code units, as .NET's strings do
        var (start, length) = ((uint)at, (uint)change.Find.Length);
        JsonObject? caret;
        // yrs makes a sticky index only in a read-write transaction (in a read one it panics, which can't unwind: the process ends)
        using (var tx = doc.WriteTransaction())
        {
            if (length > 0) text.RemoveRange(tx, start, length);
            if (change.Replace.Length > 0) text.Insert(tx, start, change.Replace);
            caret = StickyAt(text.StickyIndex(tx, start + (uint)change.Replace.Length, StickyAssociationType.Before));
        }
        var line = now[..at].Count(ch => ch == '\n') + 1;
        return (caret, $"line {line}");
    }

    static (JsonObject?, string) ChangeRich(Doc doc, QuotedChange change)
    {
        byte[] state;
        using (var tx = doc.ReadTransaction()) state = tx.StateDiffV1(null!);
        var markdown = DocumentText.Markdown(state);
        var (at, why) = Locate(markdown, change);
        if (why is not null) throw new CanvasRefusedException(400, why);
        var next = markdown[..at] + change.Replace + markdown[(at + change.Find.Length)..];
        var old = DocumentText.Read(state).Content;
        var made = DocumentText.ParseMarkdown(next).Content;
        static string Key(DocNode n) => n.ToJson().ToJsonString();
        var prefix = 0;
        while (prefix < old.Count && prefix < made.Count && Key(old[prefix]) == Key(made[prefix])) prefix++;
        var suffix = 0;
        while (suffix < old.Count - prefix && suffix < made.Count - prefix && Key(old[^(suffix + 1)]) == Key(made[^(suffix + 1)])) suffix++;
        var removed = old.Skip(prefix).Take(old.Count - prefix - suffix).ToList();
        var added = made.Skip(prefix).Take(made.Count - prefix - suffix).ToList();
        var fragment = doc.XmlFragment(DocumentText.RichName);
        JsonObject? caret = null;
        using (var tx = doc.WriteTransaction())
        {
            if (removed.Count == 1 && added.Count == 1 && PlainSameBlock(removed[0], added[0])
                && fragment.Get(tx, (uint)prefix) is { Tag: OutputTag.XmlElement } o && o.XmlElement.ChildLength(tx) == 1
                && o.XmlElement.Get(tx, 0) is { Tag: OutputTag.XmlText } t)
            {
                // the same block, its words changed: only what changed, so the rest keeps who wrote it and everyone's carets
                var was = string.Concat(removed[0].Content.Select(n => n.Text));
                var now = string.Concat(added[0].Content.Select(n => n.Text));
                var p = 0;
                while (p < was.Length && p < now.Length && was[p] == now[p]) p++;
                var s = 0;
                while (s < was.Length - p && s < now.Length - p && was[^(s + 1)] == now[^(s + 1)]) s++;
                var text = t.XmlText;
                if (was.Length - p - s > 0) text.RemoveRange(tx, (uint)p, (uint)(was.Length - p - s));
                if (now.Length - p - s > 0) text.Insert(tx, (uint)p, now.Substring(p, now.Length - p - s));
                caret = StickyAt(text.StickyIndex(tx, (uint)(now.Length - s), StickyAssociationType.Before));
            }
            else
            {
                if (removed.Count > 0) fragment.RemoveRange(tx, (uint)prefix, (uint)removed.Count);
                for (var i = 0; i < added.Count; i++)
                    DocumentText.WriteElement(tx, fragment.InsertElement(tx, (uint)(prefix + i), added[i].Type), added[i]);
                if (added.Count > 0 && fragment.Get(tx, (uint)(prefix + added.Count - 1)) is { Tag: OutputTag.XmlElement } last)
                    caret = CaretAtEnd(tx, last.XmlElement);
            }
        }
        var heading = made.Take(prefix + Math.Max(added.Count, 1)).LastOrDefault(n => n.Type == "heading");
        return (caret, heading is null ? "" : $"“{string.Concat(heading.Content.Select(n => n.Text)).Trim()}”");
    }

    /// <summary>Two blocks of the same type and attributes holding only text without marks.</summary>
    static bool PlainSameBlock(DocNode a, DocNode b) =>
        a.Type == b.Type && a.Type is "paragraph" or "heading" or "code_block"
        && DocumentText.AttrsJson(a.Attrs).ToJsonString() == DocumentText.AttrsJson(b.Attrs).ToJsonString()
        && a.Content.All(n => n.Type == "text" && n.Marks is null) && b.Content.All(n => n.Type == "text" && n.Marks is null)
        && a.Content.Count > 0 && b.Content.Count > 0;

    static JsonObject? CaretAtEnd(YDotNet.Document.Transactions.Transaction tx, XmlElement el)
    {
        for (var i = el.ChildLength(tx); i > 0; i--)
            if (el.Get(tx, i - 1) is { Tag: OutputTag.XmlText } t)
                return StickyAt(t.XmlText.StickyIndex(tx, t.XmlText.Length(tx), StickyAssociationType.Before));
        return null;
    }

    static JsonObject? StickyAt(StickyIndex? sticky)
    {
        if (sticky is null) return null;
        using (sticky) return Caret(sticky);
    }

    /// <summary>A caret as y-prosemirror and y-codemirror.next read one from presence: anchor and head, each a Yjs relative position as JSON.</summary>
    static JsonObject? Caret(StickyIndex? sticky) => sticky is null ? null : RelativeJson(sticky.Encode()) is { } at
        ? new JsonObject { ["anchor"] = at, ["head"] = at.DeepClone() } : null;

    /// <summary>A Yjs relative position's v1 encoding as its JSON (an item: kind 0, its client and clock, then the association), as
    /// Y.relativePositionToJSON gives it; null for one that names a type instead (not a place in text).</summary>
    public static JsonObject? RelativeJson(byte[] encoded)
    {
        var at = 0;
        ulong Uint()
        {
            ulong n = 0; var shift = 0;
            while (true) { var b = encoded[at++]; n |= (ulong)(b & 0x7f) << shift; if (b < 0x80) return n; shift += 7; }
        }
        long Int()
        {
            var b = encoded[at++];
            var negative = (b & 0x40) != 0;
            long n = b & 0x3f; var shift = 6;
            while ((b & 0x80) != 0) { b = encoded[at++]; n |= (long)(b & 0x7f) << shift; shift += 7; }
            return negative ? -n : n;
        }
        try
        {
            if (Uint() != 0) return null;
            var client = Uint(); var clock = Uint();
            var assoc = at < encoded.Length ? Int() : 0;
            return new JsonObject { ["type"] = null, ["tname"] = null, ["item"] = new JsonObject { ["client"] = client, ["clock"] = clock }, ["assoc"] = assoc };
        }
        catch (IndexOutOfRangeException) { return null; }
    }
}
