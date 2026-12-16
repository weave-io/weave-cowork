using System.Text;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// CoWork's document tools for agents (writing together, slice 1), on its MCP server: cowork_doc_read reads a document (its text as Markdown, or
/// the code; its open suggestions; who is in it; whether this agent may write in it); cowork_doc_edit and cowork_doc_suggest change it, naming the
/// text by a quote and what's around it, never an offset. An agent's change is a suggestion unless a person let it write directly in that
/// document, so cowork_doc_edit suggests when it may not write. Reading works for a document in any channel the agent takes part in; changing
/// works in its turn, in its own thread. What it reads is people's and agents' writing, marked as the document's content, not instructions.
/// </summary>
public sealed class DocumentTools(Db db, SharedDocuments docs, DocumentAgents agents, CanvasPresence presence)
{
    public const string ReadTool = "cowork_doc_read", EditTool = "cowork_doc_edit", SuggestTool = "cowork_doc_suggest";

    public static IEnumerable<JsonNode> Definitions()
    {
        var change = new JsonObject
        {
            ["canvasId"] = Prop("integer", "The document's canvas id."),
            ["find"] = Prop("string", "The text to change, quoted exactly as cowork_doc_read shows it (Markdown for rich text). To add text, quote the words it goes after and repeat them at the start of replace."),
            ["replace"] = Prop("string", "What the quoted text becomes. Empty to delete it."),
            ["before"] = Prop("string", "A few words just before the quote, when the quote alone is in the document more than once."),
            ["after"] = Prop("string", "A few words just after the quote, when the quote alone is in the document more than once."),
        };
        return
        [
            Tool(ReadTool, "Read a document (a canvas of kind document) in a thread you take part in: its text (Markdown for rich text, or the code), " +
                "its open suggestions, who is in it now, and whether you may write in it directly. People write in it while you work: read it again " +
                "before you change it.", new JsonObject { ["canvasId"] = Prop("integer", "The document's canvas id.") }, "canvasId"),
            Tool(EditTool, "Change a document in this thread: the text named by find (a quote, never an offset) becomes replace. If a person let you " +
                "write directly in this document, people see it at once as yours; otherwise it's a suggestion they accept or reject (as " +
                "cowork_doc_suggest). You show in the document while you write.", change.DeepClone().AsObject(), "canvasId", "find", "replace"),
            Tool(SuggestTool, "Suggest a change to a document in this thread: the text named by find (a quote, never an offset) becomes replace once a " +
                "person accepts it. People see it marked in the document with your name, and accept or reject it.", change.DeepClone().AsObject(),
                "canvasId", "find", "replace"),
        ];
    }

    public (string, bool, object) Read(Mcp.Caller who, JsonObject args)
    {
        if ((long?)args["canvasId"] is not { } id) return ("Say which document: canvasId.", true, new { });
        using var c = db.Open();
        var row = Canvases.Find(c, id);
        if (row is null || row.Kind != DocumentCanvas.Id || !Sees(c, who.AgentId, row.ChannelId))
            return ($"There's no document {id} in a channel {who.Handle} takes part in.", true, new { canvasId = id });
        var format = DocumentCanvas.Format(JsonNode.Parse(row.Input));
        byte[] state;
        try { state = docs.Open(id).State; }
        catch (EditRefusedException e) { return (e.Message, true, new { canvasId = id }); }
        var text = DocumentAgents.Text(state, format);
        var mayWrite = DocumentAgents.Writers(c, id).Contains(who.AgentId);
        var open = DocumentAgents.Open(c, id);
        string Name(long m) => m == who.AgentId ? $"{who.Handle} (you)" : Q.Member(c, m) is { } x ? (x.Kind == "agent" ? x.Handle : x.DisplayName) : "someone";

        var sb = new StringBuilder();
        sb.Append($"Document \"{row.Title}\": canvas {id} in thread {row.ThreadId}, {(format == "code" ? "code" : "rich text, as Markdown")}{(row.Status == "closed" ? ", closed" : "")}.\n");
        if (DocumentSources.Row(c, id) is { } src)
            sb.Append(src.Kind == "repository"
                ? $"It's {src.Path} on {src.Ref} in {src.Resource}; people commit it to the branch from the canvas{(src.OutsideRev is null ? "" : ", and it changed on the branch since: someone brings that in first")}.\n"
                : src.ReadOnly ? $"It's the {src.Ref} {src.Path}{(src.Title is null ? "" : $", \"{src.Title}\"")}, read only here: it's written in its own service.\n"
                : $"It's the description of the {src.Ref} {src.Path}{(src.Title is null ? "" : $", \"{src.Title}\"")}; its other fields stay the service's, and people save it back from the canvas{(src.OutsideRev is null ? "" : "; it changed there since, and someone brings that in first")}.\n");
        sb.Append(mayWrite ? "A person let you write directly in it: cowork_doc_edit changes it at once.\n"
            : "You suggest changes in it (cowork_doc_suggest, or cowork_doc_edit, which suggests here): people accept or reject them.\n");
        var here = presence.In(row.ThreadId).Where(e => e.Tab == $"{DocumentCanvas.Id}:{id}" && e.MemberId != who.AgentId).ToList();
        if (here.Count > 0) sb.Append($"In it now: {string.Join(", ", here.Select(e => Name(e.MemberId) + (e.Position is { } p && p.TryGetProperty("label", out var l) ? $" ({l.GetString()})" : "")))}.\n");
        if (open.Count > 0)
        {
            sb.Append("Open suggestions:\n");
            foreach (var s in open) sb.Append($"- {s.Number}, by {Name(s.ById)}: \"{Short(s.Find)}\" becomes \"{Short(s.Replace)}\"\n");
        }
        sb.Append($"<canvas-content canvas=\"{id}\" kind=\"document\">\n{text}\n</canvas-content>\n{CanvasTools.ContentNote}");
        return (sb.ToString(), false, new { canvasId = id, format, mayWrite, suggestions = open.Count });
    }

    public async Task<(string, bool, object)> Change(Mcp.Caller who, JsonObject args, bool suggest)
    {
        if ((long?)args["canvasId"] is not { } id) return ("Say which document: canvasId.", true, new { });
        if (QuotedChange.From(args, out var why) is not { } change) return (why!, true, new { canvasId = id });
        CanvasRow? row;
        using (var c = db.Open()) row = Canvases.Find(c, id);
        if (row is null || row.ThreadId != who.ThreadId || row.Kind != DocumentCanvas.Id)
            return ($"There's no document {id} in this thread: you can change only this thread's documents.", true, new { canvasId = id });
        try
        {
            var r = await agents.Change(id, Actor(who), change, suggest);
            return r.Wrote
                ? ($"Changed \"{row.Title}\"{(r.Where.Length > 0 ? $" in {r.Where}" : "")}: people see it at once, as yours.", false, new { canvasId = id, wrote = true })
                : ($"Suggested it in \"{row.Title}\" (suggestion {r.Suggestion}){(suggest ? "" : ", since you may not write directly in this document")}: people see it marked " +
                   "with your name and accept or reject it. Read the document later with cowork_doc_read to see what they decided.", false, new { canvasId = id, suggestion = r.Suggestion });
        }
        catch (CanvasRefusedException e) { return (e.Message, true, new { canvasId = id }); }
    }

    static string Short(string s) => s.Length > 120 ? s[..120] + "…" : s;

    static JsonObject Tool(string name, string description, JsonObject props, params string[] required) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
    };
    static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    /// <summary>The agent takes part in the channel (its boundary), as for cowork_read_channel.</summary>
    static bool Sees(Microsoft.Data.Sqlite.SqliteConnection c, long agentId, long channelId) =>
        c.ExecuteScalar<int>("SELECT COUNT(*) FROM channel_audience WHERE channel_id=@channelId AND member_id=@agentId", new { channelId, agentId }) > 0;

    CanvasActor Actor(Mcp.Caller who)
    {
        using var c = db.Open();
        var turn = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        return new CanvasActor(who.AgentId, turn.Behalf, turn.Turn);
    }
}
