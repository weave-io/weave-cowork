using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using JsonObject = System.Text.Json.Nodes.JsonObject;
using JsonArray = System.Text.Json.Nodes.JsonArray;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Extensions.Tables;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Transactions;
using YDotNet.Document.Types.XmlElements;
using YDotNet.Document.Types.XmlFragments;
using YDotNet.Document.Types.XmlTexts;

namespace CoWork.Server;

/// <summary>One node of a rich-text document, in ProseMirror's terms and with prosemirror-markdown's schema (the one the browser's editor uses):
/// a block (paragraph, heading, list, …) with its children, or a text with its marks. <see cref="ToJson"/> is ProseMirror's own JSON for it.</summary>
public sealed record DocNode(string Type, IReadOnlyDictionary<string, object?> Attrs, IReadOnlyList<DocNode> Content, string? Text = null, IReadOnlyList<DocMark>? Marks = null)
{
    public static DocNode Block(string type, IReadOnlyList<DocNode> content, IReadOnlyDictionary<string, object?>? attrs = null) => new(type, attrs ?? NoAttrs, content);
    public static DocNode Leaf(string type, IReadOnlyDictionary<string, object?>? attrs = null) => new(type, attrs ?? NoAttrs, []);
    public static DocNode TextOf(string text, IReadOnlyList<DocMark>? marks = null) => new("text", NoAttrs, [], text, marks is { Count: > 0 } ? marks : null);
    public static readonly IReadOnlyDictionary<string, object?> NoAttrs = new Dictionary<string, object?>();

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["type"] = Type };
        if (Attrs.Count > 0) o["attrs"] = DocumentText.AttrsJson(Attrs);
        if (Content.Count > 0) o["content"] = new JsonArray([.. Content.Select(c => (JsonNode)c.ToJson())]);
        if (Marks is { Count: > 0 }) o["marks"] = new JsonArray([.. Marks.Select(m => (JsonNode)m.ToJson())]);
        if (Text is not null) o["text"] = Text;
        return o;
    }
}

/// <summary>A mark on a text (em, strong, link, code), with its attributes (a link's href and title).</summary>
public sealed record DocMark(string Type, IReadOnlyDictionary<string, object?> Attrs)
{
    public JsonObject ToJson()
    {
        var o = new JsonObject { ["type"] = Type };
        if (Attrs.Count > 0) o["attrs"] = DocumentText.AttrsJson(Attrs);
        return o;
    }
}

/// <summary>
/// A document's text, read from and written to its shared state (a Yjs document) without a browser: what an agent reads (cowork_doc_read), a
/// canvas's card, and a document seeded from Markdown (an artifact's version) before anyone opens it.
/// <list type="bullet">
/// <item>Code is one Y.Text named <see cref="CodeName"/>, as y-codemirror.next binds it.</item>
/// <item>Rich text is one Y.XmlFragment named <see cref="RichName"/>, as y-prosemirror binds it, with prosemirror-markdown's schema: an element per
/// block named by its node type, its attributes as they are (numbers and booleans too), and runs of text as an XmlText whose formatting is the
/// marks (<c>{ strong: {} }</c>, <c>{ link: { href, title } }</c>). Markdown is read as prosemirror-markdown's parser reads it (CommonMark, no
/// HTML: HTML stays text) and written as its serializer writes it.</item>
/// </list>
/// </summary>
public static class DocumentText
{
    public const string CodeName = "code";
    public const string RichName = "prosemirror";

    // ---- the schema's attributes and their defaults (prosemirror-markdown's schema), in its order ----
    static readonly Dictionary<string, (string Name, object? Default)[]> NodeAttrs = new()
    {
        ["heading"] = [("level", 1L)],
        ["code_block"] = [("params", "")],
        ["ordered_list"] = [("order", 1L), ("tight", false)],
        ["bullet_list"] = [("tight", false)],
        ["image"] = [("src", null), ("alt", null), ("title", null)],
        // tables, in prosemirror-tables' names, each cell with its column's alignment (the editor's schema, web/src/components/canvas/document/markdown.ts)
        ["table_header"] = [("colspan", 1L), ("rowspan", 1L), ("colwidth", null), ("align", null)],
        ["table_cell"] = [("colspan", 1L), ("rowspan", 1L), ("colwidth", null), ("align", null)],
    };
    static readonly Dictionary<string, (string Name, object? Default)[]> MarkAttrs = new() { ["link"] = [("href", null), ("title", null)] };
    /// <summary>The marks in the schema's order, which is the order ProseMirror keeps them on a text.</summary>
    static readonly string[] MarkOrder = ["em", "strong", "link", "code"];
    static readonly HashSet<string> Inline = ["text", "image", "hard_break"];

    internal static JsonObject AttrsJson(IReadOnlyDictionary<string, object?> attrs)
    {
        var o = new JsonObject();
        foreach (var (k, v) in attrs) o[k] = v switch { null => null, string s => s, bool b => b, long l => l, int i => i, double d => d, _ => v.ToString() };
        return o;
    }

    // =========================================================================================== reading and writing the shared state

    /// <summary>The text of a code document.</summary>
    public static string Code(byte[] state)
    {
        using var doc = Load(state);
        var text = doc.Text(CodeName);
        using var tx = doc.ReadTransaction();
        return text.String(tx);
    }

    /// <summary>A rich-text document as Markdown.</summary>
    public static string Markdown(byte[] state) => ToMarkdown(Read(state));

    /// <summary>A rich-text document as ProseMirror nodes (its doc node).</summary>
    public static DocNode Read(byte[] state)
    {
        using var doc = Load(state);
        var fragment = doc.XmlFragment(RichName);
        using var tx = doc.ReadTransaction();
        var blocks = new List<DocNode>();
        for (uint i = 0, n = fragment.ChildLength(tx); i < n; i++)
            if (fragment.Get(tx, i) is { Tag: OutputTag.XmlElement } o) blocks.Add(ReadElement(doc, tx, o.XmlElement));
        return DocNode.Block("doc", blocks);
    }

    /// <summary>A new document's whole state: a code document with this text.</summary>
    public static byte[] FromCode(string text)
    {
        using var doc = new Doc();
        var t = doc.Text(CodeName);
        using (var tx = doc.WriteTransaction()) t.Insert(tx, 0, text);
        return Encode(doc);
    }

    /// <summary>A new document's whole state: a rich-text document with this Markdown.</summary>
    public static byte[] FromMarkdown(string markdown) => FromNodes(ParseMarkdown(markdown));

    public static byte[] FromNodes(DocNode root)
    {
        using var doc = new Doc();
        var fragment = doc.XmlFragment(RichName);
        using (var tx = doc.WriteTransaction())
            foreach (var block in root.Content) WriteElement(tx, fragment.InsertElement(tx, fragment.ChildLength(tx), block.Type), block);
        return Encode(doc);
    }

    internal static Doc Load(byte[] state)
    {
        var doc = new Doc();
        if (state.Length == 0) return doc;
        using var tx = doc.WriteTransaction();
        if (tx.ApplyV1(state) != TransactionUpdateResult.Ok) { tx.Dispose(); doc.Dispose(); throw new ArgumentException("That isn't a Yjs document's state."); }
        return doc;
    }

    static byte[] Encode(Doc doc)
    {
        using var tx = doc.ReadTransaction();
        return tx.StateDiffV1(null!);
    }

    internal static DocNode ReadElement(Doc doc, Transaction tx, XmlElement el)
    {
        var type = el.Tag(tx) ?? "paragraph";
        var attrs = new Dictionary<string, object?>();
        foreach (var (name, dflt) in NodeAttrs.GetValueOrDefault(type, []))
            attrs[name] = YjsAttributes.Get(doc, el, tx, name) ?? dflt;
        var children = new List<DocNode>();
        for (uint i = 0, n = el.ChildLength(tx); i < n; i++)
        {
            var child = el.Get(tx, i);
            if (child?.Tag == OutputTag.XmlElement) children.Add(ReadElement(doc, tx, child.XmlElement));
            else if (child?.Tag == OutputTag.XmlText) children.AddRange(ReadText(tx, child.XmlText));
        }
        return new DocNode(type, attrs, children);
    }

    static IEnumerable<DocNode> ReadText(Transaction tx, XmlText text)
    {
        foreach (var chunk in text.Chunks(tx))
        {
            if (chunk.Data.Tag != OutputTag.String) continue;
            var s = chunk.Data.String;
            if (s.Length == 0) continue;
            var marks = new List<DocMark>();
            foreach (var (name, value) in chunk.Attributes ?? new Dictionary<string, Output>())
            {
                var attrs = new Dictionary<string, object?>();
                var given = value.Tag == OutputTag.JsonObject ? value.JsonObject : null;
                foreach (var (a, dflt) in MarkAttrs.GetValueOrDefault(name, []))
                    attrs[a] = given is not null && given.TryGetValue(a, out var v) ? Scalar(v) ?? dflt : dflt;
                marks.Add(new DocMark(name, attrs));
            }
            yield return DocNode.TextOf(s, [.. marks.OrderBy(m => Array.IndexOf(MarkOrder, m.Type) is var i and >= 0 ? i : MarkOrder.Length)]);
        }
    }

    static object? Scalar(Output o) => o.Tag switch
    {
        OutputTag.String => o.String, OutputTag.Boolean => o.Boolean, OutputTag.Long => o.Long,
        OutputTag.Double => o.Double is var d && d == Math.Floor(d) && Math.Abs(d) < 1e15 ? (long)d : o.Double,
        _ => null,
    };

    internal static void WriteElement(Transaction tx, XmlElement el, DocNode node)
    {
        foreach (var (name, value) in node.Attrs)
            if (value is not null) YjsAttributes.Set(el, tx, name, value);       // as y-prosemirror does: a null attribute isn't set
        XmlText? run = null;
        foreach (var child in node.Content)
        {
            if (child.Type == "text")
            {
                run ??= el.InsertText(tx, el.ChildLength(tx));
                run.Insert(tx, run.Length(tx), child.Text ?? "", MarksInput(child.Marks));
                continue;
            }
            run = null;
            WriteElement(tx, el.InsertElement(tx, el.ChildLength(tx), child.Type), child);
        }
    }

    /// <summary>A run's formatting: every mark, null where the run hasn't it (text inserted without formatting would take the formatting of the
    /// text before it).</summary>
    static Input MarksInput(IReadOnlyList<DocMark>? marks) =>
        Input.Object(MarkOrder.ToDictionary(type => type, type => (marks ?? []).FirstOrDefault(m => m.Type == type) is { } m
            ? Input.Object(m.Attrs.ToDictionary(a => a.Key, a => a.Value switch
            {
                null => Input.Null(), string s => Input.String(s), bool b => Input.Boolean(b), long l => Input.Long(l),
                _ => Input.Double(Convert.ToDouble(a.Value, CultureInfo.InvariantCulture)),
            }))
            : Input.Null()));

    // =========================================================================================== Markdown in

    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();      // CommonMark and GFM's pipe tables, as the editor's markdown-it

    /// <summary>Markdown as prosemirror-markdown's default parser reads it.</summary>
    public static DocNode ParseMarkdown(string markdown)
    {
        var md = Markdig.Markdown.Parse(markdown.Replace("\r\n", "\n"), Pipeline);
        return DocNode.Block("doc", Blocks(md, markdown));
    }

    static List<DocNode> Blocks(ContainerBlock container, string source)
    {
        var list = new List<DocNode>();
        foreach (var b in container) if (BlockOf(b, source) is { } n) list.Add(n);
        return list;
    }

    static DocNode? BlockOf(Block b, string source) => b switch
    {
        HeadingBlock h => DocNode.Block("heading", Inlines(h.Inline), new Dictionary<string, object?> { ["level"] = (long)h.Level }),
        ParagraphBlock p => DocNode.Block("paragraph", Inlines(p.Inline)),
        QuoteBlock q => DocNode.Block("blockquote", Blocks(q, source)),
        ThematicBreakBlock => DocNode.Leaf("horizontal_rule"),
        FencedCodeBlock f => CodeBlock(f, f.Info ?? ""),
        CodeBlock c => CodeBlock(c, ""),
        ListBlock l when l.IsOrdered => DocNode.Block("ordered_list", Items(l, source), new Dictionary<string, object?>
        {
            ["order"] = long.TryParse(l.OrderedStart, NumberStyles.None, CultureInfo.InvariantCulture, out var start) ? start : 1L, ["tight"] = !l.IsLoose,
        }),
        ListBlock l => DocNode.Block("bullet_list", Items(l, source), new Dictionary<string, object?> { ["tight"] = !l.IsLoose }),
        // markdown-it without HTML reads an HTML block as a paragraph of text, its line breaks as spaces
        HtmlBlock html => Paragraph(string.Join(" ", html.Lines.Lines.Take(html.Lines.Count).Select(l => l.ToString()))),
        Table t => TableOf(t),
        LinkReferenceDefinitionGroup => null,
        ContainerBlock c => Blocks(c, source) is { Count: > 0 } inner ? inner[0] : null,
        _ => null,
    };

    /// <summary>A pipe table: its first row the header's cells, each cell its inline text and its column's alignment.</summary>
    static DocNode TableOf(Table t)
    {
        var rows = new List<DocNode>();
        foreach (var row in t.OfType<TableRow>())
        {
            var cells = new List<DocNode>();
            var i = 0;
            foreach (var cell in row.OfType<TableCell>())
            {
                var align = i < t.ColumnDefinitions.Count ? t.ColumnDefinitions[i].Alignment switch
                {
                    TableColumnAlign.Left => "left", TableColumnAlign.Center => "center", TableColumnAlign.Right => "right", _ => null,
                } : null;
                var inline = cell.OfType<ParagraphBlock>().FirstOrDefault()?.Inline;
                cells.Add(DocNode.Block(row.IsHeader ? "table_header" : "table_cell", Inlines(inline),
                    new Dictionary<string, object?> { ["colspan"] = 1L, ["rowspan"] = 1L, ["colwidth"] = null, ["align"] = align }));
                i++;
            }
            rows.Add(DocNode.Block("table_row", cells));
        }
        return DocNode.Block("table", rows);
    }

    static DocNode Paragraph(string text) => DocNode.Block("paragraph", text.Length == 0 ? [] : [DocNode.TextOf(text)]);

    static DocNode CodeBlock(LeafBlock c, string info)
    {
        var text = string.Join("\n", c.Lines.Lines.Take(c.Lines.Count).Select(l => l.ToString()));
        return DocNode.Block("code_block", text.Length == 0 ? [] : [DocNode.TextOf(text)], new Dictionary<string, object?> { ["params"] = info });
    }

    static List<DocNode> Items(ListBlock l, string source) =>
        [.. l.OfType<ListItemBlock>().Select(item => DocNode.Block("list_item", Blocks(item, source) is { Count: > 0 } inner ? inner : [DocNode.Block("paragraph", [])]))];

    static List<DocNode> Inlines(ContainerInline? container)
    {
        var raw = new List<DocNode>();
        Walk(container, [], raw);
        // ProseMirror joins neighbouring texts with the same marks, and never keeps an empty one
        var merged = new List<DocNode>();
        foreach (var n in raw)
        {
            if (n.Type == "text" && string.IsNullOrEmpty(n.Text)) continue;
            if (n.Type == "text" && merged.Count > 0 && merged[^1] is { Type: "text" } prev && SameMarks(prev.Marks, n.Marks))
                merged[^1] = prev with { Text = prev.Text + n.Text };
            else merged.Add(n);
        }
        return merged;
    }

    static bool SameMarks(IReadOnlyList<DocMark>? a, IReadOnlyList<DocMark>? b) =>
        (a ?? []).Count == (b ?? []).Count && (a ?? []).Zip(b ?? []).All(p => p.First.Type == p.Second.Type && p.First.Attrs.Count == p.Second.Attrs.Count
            && p.First.Attrs.All(kv => p.Second.Attrs.TryGetValue(kv.Key, out var v) && Equals(v, kv.Value)));

    static IReadOnlyList<DocMark> With(IReadOnlyList<DocMark> marks, DocMark mark) =>
        marks.Any(m => m.Type == mark.Type) ? marks : [.. marks.Append(mark).OrderBy(m => Array.IndexOf(MarkOrder, m.Type))];

    static void Walk(ContainerInline? container, IReadOnlyList<DocMark> marks, List<DocNode> into)
    {
        for (var i = container?.FirstChild; i is not null; i = i.NextSibling)
        {
            switch (i)
            {
                case LiteralInline lit: into.Add(DocNode.TextOf(lit.Content.ToString(), marks)); break;
                case HtmlEntityInline ent: into.Add(DocNode.TextOf(ent.Transcoded.ToString(), marks)); break;
                case HtmlInline html: into.Add(DocNode.TextOf(html.Tag, marks)); break;
                case CodeInline code: into.Add(DocNode.TextOf(code.Content, With(marks, new DocMark("code", DocNode.NoAttrs)))); break;
                case LineBreakInline br when br.IsHard: into.Add(DocNode.Leaf("hard_break")); break;
                case LineBreakInline: into.Add(DocNode.TextOf(" ", marks)); break;
                case AutolinkInline auto:
                    var href = auto.IsEmail ? "mailto:" + auto.Url : auto.Url;
                    into.Add(DocNode.TextOf(auto.Url, With(marks, Link(href, null))));
                    break;
                case LinkInline link when link.IsImage:
                    var alt = new StringBuilder();
                    PlainText(link, alt);
                    into.Add(DocNode.Leaf("image", new Dictionary<string, object?> { ["src"] = link.Url ?? "", ["alt"] = alt.ToString(), ["title"] = Nullify(link.Title) }));
                    break;
                case LinkInline link: Walk(link, With(marks, Link(link.Url ?? "", Nullify(link.Title))), into); break;
                case EmphasisInline em: Walk(em, With(marks, new DocMark(em.DelimiterCount >= 2 ? "strong" : "em", DocNode.NoAttrs)), into); break;
                case ContainerInline c: Walk(c, marks, into); break;
            }
        }
    }

    static string? Nullify(string? s) => string.IsNullOrEmpty(s) ? null : s;
    static DocMark Link(string href, string? title) => new("link", new Dictionary<string, object?> { ["href"] = href, ["title"] = title });

    static void PlainText(ContainerInline c, StringBuilder into)
    {
        for (var i = c.FirstChild; i is not null; i = i.NextSibling)
            switch (i)
            {
                case LiteralInline lit: into.Append(lit.Content.ToString()); break;
                case CodeInline code: into.Append(code.Content); break;
                case HtmlEntityInline ent: into.Append(ent.Transcoded.ToString()); break;
                case LineBreakInline: into.Append(' '); break;
                case ContainerInline inner: PlainText(inner, into); break;
            }
    }

    // =========================================================================================== Markdown out

    /// <summary>A rich-text document as Markdown, as prosemirror-markdown's serializer writes it (bullets as "-").</summary>
    public static string ToMarkdown(DocNode root)
    {
        var sb = new StringBuilder();
        WriteBlocks(root.Content, sb, "");
        return sb.ToString().TrimEnd('\n') + (sb.Length > 0 ? "\n" : "");
    }

    /// <summary>Blocks, each followed by a blank line; every line after the first of each is prefixed by <paramref name="indent"/> (the caller
    /// writes the first line's own prefix).</summary>
    static void WriteBlocks(IReadOnlyList<DocNode> blocks, StringBuilder sb, string indent, bool tight = false)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (i > 0) sb.Append(tight ? "\n" : "\n\n").Append(indent);
            WriteBlock(blocks[i], sb, indent);
        }
    }

    static void WriteBlock(DocNode b, StringBuilder sb, string indent)
    {
        switch (b.Type)
        {
            case "heading":
                sb.Append('#', (int)Math.Clamp(Convert.ToInt64(b.Attrs.GetValueOrDefault("level") ?? 1L, CultureInfo.InvariantCulture), 1, 6)).Append(' ');
                sb.Append(InlineMarkdown(b.Content).Replace("\n", " "));
                break;
            case "paragraph":
                sb.Append(InlineMarkdown(b.Content).Replace("\n", "\n" + indent));
                break;
            case "blockquote":
            {
                var inner = new StringBuilder();
                WriteBlocks(b.Content, inner, "");
                sb.Append(string.Join("\n" + indent, inner.ToString().Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l)));
                break;
            }
            case "code_block":
            {
                var text = string.Concat(b.Content.Select(c => c.Text));
                var fence = new string('`', Math.Max(3, LongestRun(text, '`') + 1));
                sb.Append(fence).Append(b.Attrs.GetValueOrDefault("params") as string ?? "").Append('\n').Append(indent);
                if (text.Length > 0) sb.Append(text.Replace("\n", "\n" + indent)).Append('\n').Append(indent);
                sb.Append(fence);
                break;
            }
            case "horizontal_rule": sb.Append("---"); break;
            case "bullet_list":
            case "ordered_list":
            {
                var ordered = b.Type == "ordered_list";
                var start = ordered ? Convert.ToInt64(b.Attrs.GetValueOrDefault("order") ?? 1L, CultureInfo.InvariantCulture) : 0;
                var tight = b.Attrs.GetValueOrDefault("tight") is true;
                var width = ordered ? (start + b.Content.Count - 1).ToString(CultureInfo.InvariantCulture).Length : 0;
                for (var i = 0; i < b.Content.Count; i++)
                {
                    if (i > 0) sb.Append(tight ? "\n" : "\n\n").Append(indent);
                    var marker = ordered ? (start + i).ToString(CultureInfo.InvariantCulture).PadLeft(width) + ". " : "- ";
                    sb.Append(marker);
                    WriteBlocks(b.Content[i].Content, sb, indent + new string(' ', marker.Length), tight);     // a tight list's items keep their blocks together too
                }
                break;
            }
            case "list_item": WriteBlocks(b.Content, sb, indent); break;
            case "table": WriteTable(b, sb, indent); break;
            default: sb.Append(InlineMarkdown(b.Content)); break;
        }
    }

    /// <summary>A table as a pipe table, as the editor's serializer writes it: the first row is the header, then the alignment rule, then the rows.</summary>
    static void WriteTable(DocNode table, StringBuilder sb, string indent)
    {
        var rows = table.Content.Select(r => r.Content.Select(c => InlineMarkdown(c.Content).Replace("\n", " ").Replace("|", "\\|").Trim()).ToList()).ToList();
        var width = Math.Max(1, rows.Count == 0 ? 0 : rows.Max(r => r.Count));
        var aligns = table.Content.FirstOrDefault()?.Content.Select(c => c.Attrs.GetValueOrDefault("align") as string).ToList() ?? [];
        string Line(IReadOnlyList<string> cells) => "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => i < cells.Count ? cells[i] : "")) + " |";
        string Rule(string? a) => a switch { "center" => ":---:", "right" => "---:", "left" => ":---", _ => "---" };
        var lines = new List<string> { Line(rows.FirstOrDefault() ?? []), "| " + string.Join(" | ", Enumerable.Range(0, width).Select(i => Rule(i < aligns.Count ? aligns[i] : null))) + " |" };
        lines.AddRange(rows.Skip(1).Select(Line));
        sb.Append(string.Join("\n" + indent, lines));
    }

    static int LongestRun(string s, char c)
    {
        int best = 0, run = 0;
        foreach (var ch in s) { run = ch == c ? run + 1 : 0; best = Math.Max(best, run); }
        return best;
    }

    static string InlineMarkdown(IReadOnlyList<DocNode> nodes)
    {
        var sb = new StringBuilder();
        IReadOnlyList<DocMark> open = [];
        void Close(int keep)
        {
            for (var k = open.Count - 1; k >= keep; k--) sb.Append(CloseMark(open[k]));
            open = [.. open.Take(keep)];
        }
        foreach (var n in nodes)
        {
            var marks = n.Type == "text" ? n.Marks ?? [] : [];
            // a code mark can't hold other marks inside it; keep it innermost
            var wanted = marks.Where(m => m.Type != "code").ToList();
            var same = 0;
            while (same < open.Count && same < wanted.Count && SameMarks([open[same]], [wanted[same]])) same++;
            Close(same);
            foreach (var m in wanted.Skip(same)) sb.Append(OpenMark(m));
            open = wanted;
            switch (n.Type)
            {
                case "text" when marks.Any(m => m.Type == "code"):
                {
                    var t = n.Text ?? "";
                    var ticks = new string('`', LongestRun(t, '`') + 1);
                    var pad = t.StartsWith('`') || t.EndsWith('`') ? " " : "";
                    sb.Append(ticks).Append(pad).Append(t).Append(pad).Append(ticks);
                    break;
                }
                case "text": sb.Append(Escape(n.Text ?? "", sb.Length == 0 || sb[^1] == '\n')); break;
                case "hard_break": sb.Append("\\\n"); break;
                case "image":
                    sb.Append("![").Append(Escape(n.Attrs.GetValueOrDefault("alt") as string ?? "", false)).Append("](").Append(n.Attrs.GetValueOrDefault("src") as string ?? "");
                    if (n.Attrs.GetValueOrDefault("title") is string title) sb.Append(" \"").Append(title.Replace("\"", "\\\"")).Append('"');
                    sb.Append(')');
                    break;
            }
        }
        Close(0);
        return sb.ToString();
    }

    static string OpenMark(DocMark m) => m.Type switch { "em" => "*", "strong" => "**", "link" => "[", _ => "" };

    static string CloseMark(DocMark m) => m.Type switch
    {
        "em" => "*",
        "strong" => "**",
        "link" => "](" + (m.Attrs.GetValueOrDefault("href") as string ?? "") + (m.Attrs.GetValueOrDefault("title") is string t ? $" \"{t.Replace("\"", "\\\"")}\"" : "") + ")",
        _ => "",
    };

    /// <summary>Escapes what Markdown would read as markup, as prosemirror-markdown's serializer does.</summary>
    static string Escape(string text, bool atLineStart)
    {
        var s = System.Text.RegularExpressions.Regex.Replace(text, @"[`*\\~\[\]_]", m => "\\" + m.Value);
        if (atLineStart)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s, @"^(\+[ ]|[\-*>])", m => "\\" + m.Value);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"^(\s*)(#{1,6})(\s|$)", m => m.Groups[1].Value + "\\" + m.Groups[2].Value + m.Groups[3].Value);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"^(\s*\d+)\.\s", m => m.Groups[1].Value + "\\. ");
        }
        return s;
    }
}
