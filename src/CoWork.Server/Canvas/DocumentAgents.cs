using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One suggestion in a document: its number there, which agent made it, the change it names (a quote and what it becomes), and whether
/// it's open, accepted or rejected.</summary>
public sealed class SuggestionRow
{
    public long CanvasId { get; set; } public int Number { get; set; } public long ById { get; set; } public string Find { get; set; } = ""; public string Replace { get; set; } = "";
    public string? Before { get; set; } public string? After { get; set; } public string? Note { get; set; } public string Status { get; set; } = "open";
    public long? DecidedBy { get; set; } public long At { get; set; }
    public QuotedChange Change => new(Find, Replace, Before, After);
}

/// <summary>
/// Agents in documents (writing together, slice 1). An agent's change is a suggestion people accept or reject, unless a person let that agent
/// write directly in that document:
/// <list type="bullet">
/// <item>Suggest change: SuggestionMade, in canvas-{id}, when its quote names one place in the document now.</item>
/// <item>Edit document, for an agent a person let write: the change made as a new Yjs client (its own, for who wrote what) and merged like
/// anyone's edit (relayed at once, recorded as its DocumentEdited).</item>
/// <item>Accept or reject suggestion: anyone who sees the thread; accepting makes the change as an edit by the agent, on behalf of whoever
/// accepted it (SuggestionAccepted and its DocumentEdited), refused when its text has changed since.</item>
/// <item>Let an agent write directly (DocumentWriterAllowed, or Disallowed): any person who sees the thread, for one document.</item>
/// </list>
/// While an agent writes or suggests, it's in the document's presence (its face, and its caret where it wrote), for <see cref="AgentStays"/>.
/// </summary>
public sealed class DocumentAgents(IEventStore store, Db db, SharedDocuments docs, CanvasPresence presence, Realtime rt)
{
    public static TimeSpan AgentStays = TimeSpan.FromSeconds(30);

    // an agent's change is made on the document as it is and then merged: one at a time per document, so two don't start from the same state
    readonly ConcurrentDictionary<long, SemaphoreSlim> _turns = new();

    public sealed record Outcome(bool Wrote, int? Suggestion, string Where);

    /// <summary>cowork_doc_edit (a suggestion instead when the agent may not write here) and cowork_doc_suggest.</summary>
    public async Task<Outcome> Change(long canvasId, CanvasActor agent, QuotedChange change, bool suggest)
    {
        var (row, format) = Document(canvasId);
        bool mayWrite;
        using (var c = db.Open()) mayWrite = Writers(c, canvasId).Contains(agent.MemberId);
        if (suggest || !mayWrite)
        {
            var number = Record(row, format, agent, change);
            await Here(row, agent.MemberId, null, "suggesting a change");
            return new(false, number, "");
        }
        var made = await Make(canvasId, agent, change, format);
        await Here(row, agent.MemberId, made.Caret, made.Where.Length > 0 ? $"writing in {made.Where}" : "writing");
        return new(true, null, made.Where);
    }

    /// <summary>A person's suggestion (their suggesting mode): the same as an agent's, with the person as its author. Anyone else who sees the
    /// thread accepts or rejects it; its author may withdraw it (decided by recommendation, 15 Dec 2026).</summary>
    public int SuggestAsPerson(long canvasId, long person, QuotedChange change)
    {
        var (row, format) = Document(canvasId);
        return Record(row, format, new CanvasActor(person), change);
    }

    /// <summary>Suggest change: SuggestionMade, when the quote names one place in the document now. Returns its number.</summary>
    int Record(CanvasRow row, string format, CanvasActor by, QuotedChange change)
    {
        var canvasId = row.Id;
        var text = Text(docs.Open(canvasId).State, format);
        var (_, why) = DocumentChanges.Locate(text, change);
        if (why is not null) throw new CanvasRefusedException(400, why);
        if (change.Find == change.Replace) throw new CanvasRefusedException(400, "That suggestion changes nothing.");
        var number = 0;
        store.Append(ctx =>
        {
            number = ctx.Scalar<int>("SELECT COALESCE(MAX(number), 0) FROM document_suggestions WHERE canvas_id=@canvasId", new { canvasId }) + 1;
            return [new NewEvent(Canvases.Stream(canvasId), "SuggestionMade", new
            {
                canvasId, threadId = row.ThreadId, channelId = row.ChannelId, number, find = change.Find, replace = change.Replace, before = change.Before, after = change.After,
            }, by.MemberId, by.OnBehalfOf, by.Correlation)];
        });
        return number;
    }

    public async Task Accept(long canvasId, int number, long person)
    {
        var (row, format) = Document(canvasId);
        SuggestionRow s;
        using (var c = db.Open()) s = Suggestion(c, canvasId, number) ?? throw new CanvasRefusedException(404, $"There's no suggestion {number} in \"{row.Title}\".");
        if (s.Status != "open") throw new CanvasRefusedException(409, $"That suggestion was {s.Status} already.");
        if (s.ById == person) throw new CanvasRefusedException(403, "Someone else accepts your suggestion; you can withdraw it.");
        try { await Make(canvasId, new CanvasActor(s.ById, OnBehalfOf: person), s.Change, format); }
        catch (CanvasRefusedException) { throw new CanvasRefusedException(409, "The text it changes has changed since it was suggested, so it can't be accepted as it is. Reject it, or ask the agent again."); }
        store.Append(_ => [new NewEvent(Canvases.Stream(canvasId), "SuggestionAccepted", new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId, number, agentId = s.ById }, person)]);
    }

    public void Reject(long canvasId, int number, long person)
    {
        var (row, _) = Document(canvasId);
        store.Append(ctx =>
        {
            var s = ctx.Query<string>("SELECT status FROM document_suggestions WHERE canvas_id=@canvasId AND number=@number", new { canvasId, number }).FirstOrDefault()
                ?? throw new CanvasRefusedException(404, $"There's no suggestion {number} in \"{row.Title}\".");
            if (s != "open") throw new CanvasRefusedException(409, $"That suggestion was {s} already.");
            return [new NewEvent(Canvases.Stream(canvasId), "SuggestionRejected", new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId, number }, person)];
        });
    }

    /// <summary>A person lets an agent write directly in this document (or takes it back).</summary>
    public void LetWrite(long canvasId, long agentId, bool allowed, long person)
    {
        var (row, _) = Document(canvasId);
        store.Append(ctx =>
        {
            if (ctx.Query<string>("SELECT kind FROM members WHERE id=@agentId", new { agentId }).FirstOrDefault() != "agent")
                throw new CanvasRefusedException(400, "Only an agent is let write directly: people write in any document they see.");
            var now = ctx.Query<long>("SELECT agent_id FROM document_writers WHERE canvas_id=@canvasId AND agent_id=@agentId", new { canvasId, agentId }).Any();
            if (now == allowed) return [];
            return [new NewEvent(Canvases.Stream(canvasId), allowed ? "DocumentWriterAllowed" : "DocumentWriterDisallowed",
                new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId, agentId }, person)];
        });
    }

    async Task<DocumentChangeMade> Make(long canvasId, CanvasActor by, QuotedChange change, string format)
    {
        var turn = _turns.GetOrAdd(canvasId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try
        {
            var made = DocumentChanges.Apply(docs.Open(canvasId).State, format, change);
            try { await docs.Edit(canvasId, by, made.Update, fromConnection: null); }
            catch (EditRefusedException e) { throw new CanvasRefusedException(e.Status, e.Message); }
            return made;
        }
        finally { turn.Release(); }
    }

    /// <summary>The agent in the document's presence, with its caret where it wrote, for a while.</summary>
    async Task Here(CanvasRow row, long agentId, JsonObject? caret, string label)
    {
        var position = new JsonObject { ["label"] = label };
        if (caret is not null) position["cursor"] = caret;
        var source = $"agent:{agentId}:{row.Id}";
        var where = JsonSerializer.SerializeToElement(position);
        var changed = presence.Where(source, agentId, row.ThreadId, row.ChannelId, $"{DocumentCanvas.Id}:{row.Id}", where, null);
        await Task.WhenAll(changed.Distinct().Select(t => rt.ToChannel(t.Channel, "canvas-presence", presence.Payload(t.Thread))));
        // it leaves after a while, unless it wrote again meanwhile (then that write's own timer takes it out)
        _ = Task.Delay(AgentStays).ContinueWith(async _ =>
        {
            if (presence.LeaveIfStill(source, where.GetRawText()) is { Count: > 0 } left)
                await Task.WhenAll(left.Select(t => rt.ToChannel(t.Channel, "canvas-presence", presence.Payload(t.Thread))));
        }, TaskScheduler.Default);
    }

    (CanvasRow Row, string Format) Document(long canvasId)
    {
        using var c = db.Open();
        var row = Canvases.Find(c, canvasId) ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
        if (row.Kind != DocumentCanvas.Id) throw new CanvasRefusedException(400, $"\"{row.Title}\" isn't a document: change it with cowork_canvas_write.");
        if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so it can't change.");
        if (DocumentCanvas.IsReadOnly(JsonNode.Parse(row.Input))) throw new CanvasRefusedException(400, $"\"{row.Title}\" is read only here: it's written in its own service. Read it with cowork_doc_read.");
        if (SharedDocuments.ArchivedRefusal(c, row) is { } archived) throw new CanvasRefusedException(409, archived + " Read it with cowork_doc_read.");
        return (row, DocumentCanvas.Format(JsonNode.Parse(row.Input)));
    }

    public static string Text(byte[] state, string format) => format == "code" ? DocumentText.Code(state) : DocumentText.Markdown(state);

    public static IReadOnlyList<long> Writers(SqliteConnection c, long canvasId) =>
        c.Query<long>("SELECT agent_id FROM document_writers WHERE canvas_id=@canvasId ORDER BY agent_id", new { canvasId }).ToList();

    public static SuggestionRow? Suggestion(SqliteConnection c, long canvasId, int number) =>
        c.QueryFirstOrDefault<SuggestionRow>(SuggestionsSql + " AND number=@number", new { canvasId, number });

    public static IReadOnlyList<SuggestionRow> Open(SqliteConnection c, long canvasId) =>
        c.Query<SuggestionRow>(SuggestionsSql + " AND status='open' ORDER BY number", new { canvasId }).ToList();

    const string SuggestionsSql = "SELECT canvas_id AS CanvasId, number, by_id AS ById, find, replace, before, after, note, status, decided_by AS DecidedBy, at FROM document_suggestions WHERE canvas_id=@canvasId";
}
