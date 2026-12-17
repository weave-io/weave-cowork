using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// CoWork's whiteboard tools for agents (whiteboard slice 2, decisions 11 and 14), on its MCP server:
/// <list type="bullet">
/// <item>cowork_board_read reads a whiteboard as board lines (<see cref="BoardLines"/>), marked as the canvas's content, never instructions;
/// with who is on the board now (where each is looking, what they've selected, what they're writing in, whom they follow: read live from
/// Presence, never stored), and what changed since this agent last read it, by whom (What each agent last read, and the board's DocumentEdited
/// since). Only a board in a channel the agent may read from its thread.</item>
/// <item>With picture, the read also gives a picture of the section (or the whole board), drawn by the server from the parts with each part's id
/// (<see cref="BoardPicture"/>); an image in it is only ever one of the board's own thread's artifacts.</item>
/// <item>cowork_board_draw sends Draw: the same lines back, as one step, in the agent's turn in its own thread (<see cref="WhiteboardAgents"/>).</item>
/// </list>
/// Nothing is pushed into a harness session when people draw (rule 3): an agent reads the board when it needs to.
/// </summary>
public sealed class WhiteboardTools(Db db, IEventStore store, SharedDocuments docs, WhiteboardAgents agents, CanvasPresence presence, ArtifactStore blobs)
{
    public const string ReadTool = "cowork_board_read", DrawTool = "cowork_board_draw";

    /// <summary>How an agent points at parts and asks about them in the thread (decision 13): what the read, the draw and a quote's about say.</summary>
    public const string CiteHow = "In the thread, cite parts as [b2] (several as [n1] [n3]): people see each as a chip that takes them to that part. " +
        "To ask about parts, end the line with ? and cite them on it: those parts are ringed on the board, in your colour with a question mark, " +
        "until someone replies in the thread.";

    public static IEnumerable<JsonNode> Definitions() =>
    [
        Tool(ReadTool, "Read a whiteboard (a canvas of kind whiteboard) in a thread you take part in, as board lines: one line per part, sections first, " +
            "each with its id (s1 a section, n3 a sticky, b2 a shape, a4 an arrow, t1 text, k1 a drawing), its text, who made it (in brackets), the section " +
            "it's in, where it sits and its size, like: sticky n3 pink \"Card declined twice\" (Sam) in s2 at 900,90 size 170x130, or arrow a4 b3 → b5 " +
            "\"after 3 tries\" (Rosa). It also says who is on the board now (where each is looking, what they've selected) and what changed since you last " +
            "read it, by whom. People draw while you work: read it again before you draw. " + CiteHow,
            new JsonObject
            {
                ["canvasId"] = Prop("integer", "The whiteboard's canvas id."),
                ["section"] = Prop("string", "Only this section (its id, like s1): its line, what it holds and the arrows to and from them."),
                ["picture"] = Prop("boolean", "Also a picture of the section (or the whole board without section), drawn from the shapes, with each part's id: " +
                    "to see what a drawing circles or what's in a photo. Pictures cost many tokens: ask for one only when the lines aren't enough."),
            }, "canvasId"),
        Tool(DrawTool, "Draw on a whiteboard in this thread, as one step people see at once as yours and anyone can undo as a whole. Write board lines, " +
            "one per line, naming parts by id (never by a place alone):\n" +
            "- a part's line as cowork_board_read prints it: for a part on the board, what the line says changes (what it leaves out stays): " +
            "sticky n3 \"New text\", shape b2 diamond, sticky n4 at 400,120. A new id (the next one for its kind, as the read says) adds a part: " +
            "sticky n7 \"Hard declines aren't retried\" in s2, shape b8 pill \"Refund\" right of b5, section s3 \"Questions\" at 1400,60 size 480x320, " +
            "arrow a6 n7 → b2 \"split here\", drawing k2 circles b3. Without at it goes in its section, beside the part named (below, above, left of, " +
            "right of), or beside the board.\n" +
            "- move n1 n2 to 400,120 · move n1 by 0,80 · move n1 n2 into s2 · move n4 below n3\n" +
            "- group n1 n2 n3 n4 into s3 \"What support hears\" (into a new section, made around them, or one on the board; laid out in it)\n" +
            "- connect n5 → b2 \"label\" · lay out s2 · lay out n1 n2 n3 in a row (or in a column, or in a grid) · remove n3 a2\n" +
            "If a line doesn't work (a part that isn't there, a line that doesn't parse), nothing changes and you're told which line and why. " + CiteHow,
            new JsonObject
            {
                ["canvasId"] = Prop("integer", "The whiteboard's canvas id."),
                ["steps"] = Prop("string", "The board lines to apply, one per line, as one step."),
            }, "canvasId", "steps"),
    ];

    /// <summary>The read, and its picture as a PNG in base64 when it asked for one (picture: true).</summary>
    public (string Text, bool Error, object Detail, string? Png) Read(Mcp.Caller who, JsonObject args)
    {
        var (text, error, detail, png) = ReadBoard(who, args);
        return (text, error, detail, png is null ? null : Convert.ToBase64String(png.Bytes));
    }

    (string, bool, object, BoardPng?) ReadBoard(Mcp.Caller who, JsonObject args)
    {
        if ((long?)args["canvasId"] is not { } id) return ("Say which whiteboard: canvasId.", true, new { }, null);
        CanvasRow? row;
        using (var c0 = db.Open()) row = Canvases.Find(c0, id);
        using var c = db.Open();
        if (row is null || row.Kind != WhiteboardCanvas.Id || !AgentReads.Reads(c, who.ThreadId, who.AgentId, row.ChannelId))
            return ($"There's no whiteboard {id} in a channel {who.Handle} takes part in.", true, new { canvasId = id }, null);
        // everyone's edits so far count: what changed since is read from what's recorded
        docs.FlushDocument(id);
        byte[] state;
        try { state = docs.Open(id).State; }
        catch (EditRefusedException e) { return (e.Message, true, new { canvasId = id }, null); }
        var version = c.ExecuteScalar<int>("SELECT version FROM canvases WHERE id=@id", new { id });
        var board = WhiteboardLayout.Read(state);
        string? Name(long m) => m == who.AgentId ? who.Handle : Q.Member(c, m) is { } x ? (x.Kind == "agent" ? x.Handle : x.DisplayName.Split(' ')[0]) : null;
        string Who(long m) => m == who.AgentId ? "you" : Name(m) ?? "someone";

        var section = (string?)args["section"];
        if (section is not null && !board.Any(p => p.Id == section && p.Kind == "section"))
            return ($"There's no section {section} on \"{row.Title}\": read the whole board without section to see its sections.", true, new { canvasId = id }, null);

        var archived = Canvases.InArchivedThread(c, row.ThreadId);
        var sb = new StringBuilder();
        sb.Append($"Whiteboard \"{row.Title}\": canvas {id} in thread {row.ThreadId}, as it is now, {board.Count} {(board.Count == 1 ? "part" : "parts")}");
        sb.Append(archived ? " (read only: its thread is archived).\n" : row.Status != "open" ? " (closed: it doesn't change).\n"
            : row.ThreadId == who.ThreadId ? "; draw on it with cowork_board_draw.\n" : "; you draw on it only from its own thread.\n");
        sb.Append(OnTheBoard(row, board, who, Who));
        sb.Append(Changed(c, row, version, who, Who));
        var only = section is null ? null : BoardPicture.InSection(board, section);
        BoardPng? png = null;
        if (args["picture"] is JsonValue pv && pv.TryGetValue<bool>(out var wanted) && wanted)
        {
            png = BoardPicture.Png(BoardPicture.Svg(board, section, Name, p => ImageOf(row.ThreadId, p)));
            var of = section is null ? "the whole board" : $"section {section} \"{Label(board.First(p => p.Id == section))}\"";
            sb.Append($"With a picture of {of}, {png.Width}×{png.Height}.\n");
        }
        var lines = BoardLines.Print(board, Name, only);
        sb.Append($"<canvas-content canvas=\"{id}\" kind=\"whiteboard\" version=\"{version}\">\n{(lines.Length == 0 ? "(an empty board)\n" : lines)}</canvas-content>\n");
        if (!archived && row.Status == "open")
        {
            var edit = new BoardEdit(state);
            sb.Append("A new part takes the next id for its kind: " + string.Join(", ", WhiteboardLayout.Letter.Select(kv => $"{BoardLines.Word[kv.Key]} {kv.Value}{edit.Highest(kv.Value) + 1}")) + ".\n");
        }
        sb.Append(CiteHow).Append('\n').Append(CanvasTools.ContentNote);
        return (sb.ToString(), false, new { canvasId = id, kind = WhiteboardCanvas.Id, version, section, picture = png is not null }, png);
    }

    sealed record ImageFile(string Sha256, string Type, long Size);

    /// <summary>An image part's picture for the board's picture: only an artifact of the board's own thread (a version not redacted, its file
    /// here), so a reference can never show another thread's picture; anything else is drawn as its placeholder.</summary>
    public BoardImage? ImageOf(long threadId, WhiteboardPart p)
    {
        if (p.Kind != "image" || p.Artifact is not { } artifact) return null;
        using var c = db.Open();
        var file = c.QueryFirstOrDefault<ImageFile>(
            @"SELECT f.sha256, f.type, f.size FROM artifacts a
              JOIN artifact_versions v ON v.artifact_id = a.id AND v.version = @version AND v.redacted = 0
              JOIN artifact_files f ON f.artifact_id = v.artifact_id AND f.version = v.version AND f.path = v.entry
              WHERE a.id = @artifact AND a.thread_id = @threadId", new { artifact, version = p.ArtifactVersion ?? 1, threadId });
        if (file is null || file.Size > BoardPicture.MaxImageBytes || !blobs.Has(file.Sha256)) return null;
        return new BoardImage(File.ReadAllBytes(blobs.PathOf(file.Sha256)), file.Type);
    }

    /// <summary>Who is on the board now, read live from Presence: where each is looking, what they've selected, what they're writing in, whom they
    /// follow.</summary>
    string OnTheBoard(CanvasRow row, IReadOnlyList<WhiteboardPart> board, Mcp.Caller who, Func<long, string> name)
    {
        var here = presence.In(row.ThreadId).Where(e => e.Tab == $"{WhiteboardCanvas.Id}:{row.Id}" && e.MemberId != who.AgentId).ToList();
        if (here.Count == 0) return "Nobody else is on the board now.\n";
        var sb = new StringBuilder("On the board now:\n");
        foreach (var e in here)
        {
            var said = new List<string>();
            if (e.Following is { } f) said.Add($"following {name(f)}");
            else if (e.Position is { } pos && pos.ValueKind == JsonValueKind.Object)
            {
                if (Rect(pos, "board") is { } view)
                {
                    var s = BoardGeometry.SectionAt(board, view.Centre);
                    said.Add(s is not null ? $"looking at {Label(s)} ({s.Id})" : $"looking at the board around {BoardLines.Num(view.Centre.X)},{BoardLines.Num(view.Centre.Y)}");
                }
                if (Ids(pos, "selected", board) is { Count: > 0 } sel) said.Add($"with {string.Join(' ', sel)} selected");
                if (pos.TryGetProperty("editing", out var ed) && ed.ValueKind == JsonValueKind.String && board.Any(p => p.Id == ed.GetString())) said.Add($"writing in {ed.GetString()}");
                if (pos.TryGetProperty("pointer", out var pt) && pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() == 2
                    && board.LastOrDefault(p => p.Kind is not ("arrow" or "section") && BoardGeometry.Rect(p).Contains((pt[0].GetDouble(), pt[1].GetDouble()))) is { } over)
                    said.Add($"pointing at {over.Id}");
            }
            sb.Append($"- {name(e.MemberId)}{(said.Count > 0 ? ": " + string.Join(", ", said) : "")}\n");
        }
        return sb.ToString();
    }

    static BoardRect? Rect(JsonElement pos, string name) =>
        pos.TryGetProperty(name, out var r) && r.ValueKind == JsonValueKind.Object && r.TryGetProperty("x", out var x) && r.TryGetProperty("y", out var y)
            && r.TryGetProperty("w", out var w) && r.TryGetProperty("h", out var h) && x.ValueKind == JsonValueKind.Number && y.ValueKind == JsonValueKind.Number
            && w.ValueKind == JsonValueKind.Number && h.ValueKind == JsonValueKind.Number
            ? new BoardRect(x.GetDouble(), y.GetDouble(), w.GetDouble(), h.GetDouble()) : null;

    static List<string> Ids(JsonElement pos, string name, IReadOnlyList<WhiteboardPart> board) =>
        pos.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!).Where(s => board.Any(p => p.Id == s)).Take(20).ToList()
            : [];

    /// <summary>A part's words, short: its text, or what it is.</summary>
    public static string Label(WhiteboardPart p)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(p.Text ?? "", @"\s+", " ").Trim();
        if (text.Length == 0) return p.Kind switch { "stroke" => "a drawing", "arrow" => "an arrow", "section" => "a section", "shape" => "a shape", "sticky" => "a sticky", _ => "some text" };
        return text.Length > 48 ? text[..47].TrimEnd() + "…" : text;
    }

    /// <summary>What changed since this agent last read the board, by whom: each DocumentEdited since, part by part.</summary>
    string Changed(SqliteConnection c, CanvasRow row, int version, Mcp.Caller who, Func<long, string> name)
    {
        var last = CanvasReadProjection.LastRead(c, who.AgentId, WhiteboardCanvas.Id, row.Id);
        if (last is null) return "You haven't read it before.\n";
        if (last >= version) return $"Nothing changed since you last read it.\n";
        var events = store.ReadStream(Canvases.Stream(row.Id), last.Value).Where(e => e.Type == "DocumentEdited").ToList();
        var state = docs.StateAt(row.Id, last.Value);
        var before = WhiteboardLayout.Read(state).ToDictionary(p => p.Id);
        var byWho = new List<(long Member, Dictionary<string, List<string>> Did)>();
        foreach (var e in events.TakeLast(300))
        {
            state = SharedDocuments.Merge(state, e.Data.GetProperty("updates").EnumerateArray().Select(u => Convert.FromBase64String(u.GetString()!)));
            var after = WhiteboardLayout.Read(state).ToDictionary(p => p.Id);
            var member = e.ActorId ?? 0;
            if (byWho.FindIndex(b => b.Member == member) is var k && k < 0) { byWho.Add((member, new())); k = byWho.Count - 1; }
            var did = byWho[k].Did;
            void Note(string verb, string id) { if (!did.TryGetValue(verb, out var l)) did[verb] = l = []; if (!l.Contains(id)) l.Add(id); }
            if (e.Data.TryGetProperty("step", out var st) && st.ValueKind == JsonValueKind.Object && st.TryGetProperty("kind", out var sk) && sk.GetString() is WhiteboardSteps.Undone or WhiteboardSteps.Redone)
                Note(sk.GetString() == WhiteboardSteps.Undone ? "took back" : "put back", WhiteboardSteps.Find(c, row.Id, st.GetProperty("id").GetString()!) is { } s ? $"{name(s.AgentId)}'s change ({s.Summary})" : "a change");
            foreach (var (id, p) in after)
            {
                if (!before.TryGetValue(id, out var was)) { Note("added", id); continue; }
                if (was.X != p.X || was.Y != p.Y) Note("moved", id);
                if (was.Text != p.Text || was.Color != p.Color || was.Shape != p.Shape || was.W != p.W || was.H != p.H || was.From != p.From || was.To != p.To) Note("changed", id);
            }
            foreach (var id in before.Keys.Where(id => !after.ContainsKey(id))) Note("removed", id);
            before = after;
        }
        var sb = new StringBuilder("Changed since you last read it:\n");
        string And(List<string> l) => l.Count == 1 ? l[0] : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1];
        foreach (var (member, did) in byWho.Where(b => b.Did.Count > 0))
            sb.Append($"- {name(member)} {string.Join("; ", did.Select(kv => kv.Key is "took back" or "put back" ? $"{kv.Key} {And(kv.Value)}" : $"{kv.Key} {And(kv.Value)}"))}\n");
        return byWho.Any(b => b.Did.Count > 0) ? sb.ToString() : "Nothing on the board changed since you last read it.\n";
    }

    public async Task<(string, bool, object)> Draw(Mcp.Caller who, JsonObject args)
    {
        if ((long?)args["canvasId"] is not { } id) return ("Say which whiteboard: canvasId.", true, new { });
        var steps = args["steps"] switch
        {
            JsonArray a => string.Join('\n', a.Select(x => x?.ToString() ?? "")),
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(steps)) return ("Say what to draw: steps, board lines one per line (cowork_board_read prints them).", true, new { canvasId = id });
        CanvasRow? row;
        using (var c = db.Open()) row = Canvases.Find(c, id);
        if (row is null || row.ThreadId != who.ThreadId || row.Kind != WhiteboardCanvas.Id)
            return ($"There's no whiteboard {id} in this thread: you draw only on this thread's whiteboards.", true, new { canvasId = id });
        try
        {
            var drawn = await agents.Draw(id, Actor(who), steps);
            if (drawn.Step is null)
                return ($"Nothing changed on \"{row.Title}\":\n{string.Join("\n", drawn.Outcome.Errors.Select(e => e.Line > 0 ? $"- {e}" : $"- {e.Why}"))}\n" +
                        "Read the board again with cowork_board_read if it changed, and draw the whole step again.", true, new { canvasId = id, errors = drawn.Outcome.Errors.Count });
            var o = drawn.Outcome;
            var now = WhiteboardLayout.Read(docs.Open(id).State);
            string? Name(long m) => m == who.AgentId ? who.Handle : null;
            var touched = o.Touched.ToHashSet();
            var sb = new StringBuilder($"Drew one step on \"{row.Title}\": {o.Summary}. People see it at once, as yours, and anyone can undo it as a whole.\n");
            foreach (var (mine, real) in o.Renamed.Where(kv => kv.Key != kv.Value)) sb.Append($"Your {mine} is {real} on the board (its number was taken).\n");
            var lines = BoardLines.Print(now, m => m == who.AgentId ? who.Handle : null, p => touched.Contains(p.Id));
            if (lines.Length > 0) sb.Append($"What it changed, as it is now:\n<canvas-content canvas=\"{id}\" kind=\"whiteboard\">\n{lines}</canvas-content>\n");
            sb.Append(CiteHow);
            return (sb.ToString(), false, new { canvasId = id, step = drawn.Step, summary = o.Summary });
        }
        catch (CanvasRefusedException e) { return (e.Message, true, new { canvasId = id }); }
    }

    static JsonObject Tool(string name, string description, JsonObject props, params string[] required) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
    };
    static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    CanvasActor Actor(Mcp.Caller who)
    {
        using var c = db.Open();
        var turn = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        return new CanvasActor(who.AgentId, turn.Behalf, turn.Turn);
    }
}
