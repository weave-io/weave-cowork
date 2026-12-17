using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One agent step on a whiteboard, as the Whiteboard steps view keeps it: who drew it, what it did, the fields it changed, and whether
/// someone took it back.</summary>
public sealed class WhiteboardStepRow
{
    public long CanvasId { get; set; } public string Step { get; set; } = ""; public long AgentId { get; set; } public long? Behalf { get; set; }
    public string Summary { get; set; } = ""; public string Parts { get; set; } = "[]"; public long At { get; set; }
    public long? UndoneBy { get; set; } public long? UndoneAt { get; set; }
    public IReadOnlyList<PartChange> Changes => JsonDocument.Parse(Parts).RootElement.EnumerateArray().Select(PartChange.FromJson).ToList();
}

/// <summary>
/// The Whiteboard steps view (whiteboard slice 2), inline from DocumentEdited: each agent's Draw on a board, with the fields it changed, so anyone
/// who sees the thread can take it back as a whole, or put it back.
/// </summary>
public static class WhiteboardSteps
{
    public const string Drawn = "drawn", Undone = "undone", Redone = "redone";

    public static void Apply(ProjectionContext x, long canvasId, JsonElement step, StoredEvent e)
    {
        var id = step.GetProperty("id").GetString();
        switch (step.TryGetProperty("kind", out var k) ? k.GetString() : null)
        {
            case Drawn:
                x.Execute(@"INSERT OR REPLACE INTO whiteboard_steps(canvas_id, step, agent_id, behalf, summary, parts, at) VALUES (@canvasId,@id,@agent,@behalf,@summary,@parts,@at)",
                    new { canvasId, id, agent = e.ActorId ?? 0, behalf = e.OnBehalfOf, summary = step.GetProperty("summary").GetString() ?? "", parts = step.GetProperty("parts").GetRawText(), at = e.OccurredAt });
                break;
            case Undone:
                x.Execute("UPDATE whiteboard_steps SET undone_by=@by, undone_at=@at WHERE canvas_id=@canvasId AND step=@id", new { canvasId, id, by = e.ActorId, at = e.OccurredAt });
                break;
            case Redone:
                x.Execute("UPDATE whiteboard_steps SET undone_by=NULL, undone_at=NULL WHERE canvas_id=@canvasId AND step=@id", new { canvasId, id });
                break;
        }
    }

    const string Sql = "SELECT canvas_id AS CanvasId, step, agent_id AS AgentId, behalf, summary, parts, at, undone_by AS UndoneBy, undone_at AS UndoneAt FROM whiteboard_steps";

    public static WhiteboardStepRow? Find(SqliteConnection c, long canvasId, string step) =>
        c.QueryFirstOrDefault<WhiteboardStepRow>(Sql + " WHERE canvas_id=@canvasId AND step=@step", new { canvasId, step });

    /// <summary>A board's latest agent steps, newest first.</summary>
    public static IReadOnlyList<WhiteboardStepRow> Latest(SqliteConnection c, long canvasId, int limit = 10) =>
        c.Query<WhiteboardStepRow>(Sql + " WHERE canvas_id=@canvasId ORDER BY at DESC, rowid DESC LIMIT @limit", new { canvasId, limit }).ToList();
}

/// <summary>
/// Agents on a whiteboard (whiteboard slice 2, decision 5): an agent draws directly, each of its changes one step anyone who sees the thread can
/// take back as a whole.
/// <list type="bullet">
/// <item>Draw: the agent's board lines applied as one step (<see cref="BoardDraw"/>), made by the server as a Yjs client of the agent's own and
/// merged like anyone's edit (relayed at once; DocumentEdited for the agent, with the step: its id, what it did, each part's fields before and
/// after). Refused for a read-only board (its thread archived, or it's closed), and for a line that doesn't work (an id that isn't there).</item>
/// <item>Undo an agent's change: a person takes the whole step back, as their own edit (DocumentEdited by them, the step undone); only what still
/// is as the step left it goes back, so nobody's later change is lost. Redo puts it back the same way.</item>
/// </list>
/// While an agent draws it's on the board (its cursor where it drew, its face a rounded square), for <see cref="DocumentAgents.AgentStays"/>.
/// </summary>
public sealed class WhiteboardAgents(Db db, SharedDocuments docs, CanvasPresence presence, Realtime rt)
{
    // a step is made on the board as it is and then merged: one at a time per board, so two don't start from the same state
    readonly ConcurrentDictionary<long, SemaphoreSlim> _turns = new();

    public sealed record Drawn(string? Step, DrawOutcome Outcome);

    /// <summary>Draw: the agent's step, or why not (its outcome's errors; nothing changed).</summary>
    public async Task<Drawn> Draw(long canvasId, CanvasActor agent, string steps)
    {
        var row = Board(canvasId);
        var turn = _turns.GetOrAdd(canvasId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try
        {
            var edit = new BoardEdit(docs.Open(canvasId).State);
            var outcome = BoardDraw.Apply(edit, steps, agent.MemberId);
            if (outcome.Errors.Count > 0) return new(null, outcome);
            var written = edit.Write()!.Value;
            var id = "st-" + Guid.NewGuid().ToString("N")[..10];
            var step = new JsonObject
            {
                ["id"] = id, ["kind"] = WhiteboardSteps.Drawn, ["summary"] = outcome.Summary,
                ["parts"] = new JsonArray(edit.Changes().Select(c => (JsonNode)c.ToJson()).ToArray()),
            };
            // its cursor goes where it draws as the step lands
            var section = outcome.Where is { } at ? BoardGeometry.SectionAt(edit.Typed, at)?.Text : null;
            await Here(row, agent.MemberId, outcome.Where, outcome.Touched, section is { Length: > 0 } ? $"drawing in {section}" : "drawing");
            try { await docs.Edit(canvasId, agent, written.Update, fromConnection: null, step: step); }
            catch (EditRefusedException e) { throw new CanvasRefusedException(e.Status, e.Message); }
            return new(id, outcome);
        }
        finally { turn.Release(); }
    }

    /// <summary>Undo an agent's change (or, with <paramref name="redo"/>, put it back), by a person who sees the thread. Returns what it did.</summary>
    public async Task<string> Undo(long canvasId, string stepId, long person, bool redo)
    {
        var row = Board(canvasId);
        WhiteboardStepRow s;
        using (var c = db.Open())
            s = WhiteboardSteps.Find(c, canvasId, stepId) ?? throw new CanvasRefusedException(404, $"There's no step {stepId} on \"{row.Title}\".");
        if (!redo && s.UndoneBy is not null) throw new CanvasRefusedException(409, "That change was taken back already.");
        if (redo && s.UndoneBy is null) throw new CanvasRefusedException(409, "That change wasn't taken back, so there's nothing to put back.");
        var turn = _turns.GetOrAdd(canvasId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync();
        try
        {
            var edit = new BoardEdit(docs.Open(canvasId).State);
            foreach (var change in s.Changes) Reverse(edit, change, redo);
            if (edit.Write() is not { } written)
                throw new CanvasRefusedException(409, redo ? "Everything it changed has changed since, so there's nothing to put back." : "Everything it changed has changed since, so there's nothing to take back.");
            var step = new JsonObject { ["id"] = stepId, ["kind"] = redo ? WhiteboardSteps.Redone : WhiteboardSteps.Undone };
            try { await docs.Edit(canvasId, new CanvasActor(person), written.Update, fromConnection: null, step: step); }
            catch (EditRefusedException e) { throw new CanvasRefusedException(e.Status, e.Message); }
            return s.Summary;
        }
        finally { turn.Release(); }
    }

    /// <summary>Takes one part's change back (or puts it back): only what is still as the step left it, so a later change by anyone stays.</summary>
    static void Reverse(BoardEdit edit, PartChange change, bool redo)
    {
        var (now, target) = redo ? (change.Before, change.After) : (change.After, change.Before);
        var present = edit.Parts.TryGetValue(change.Id, out var fields);
        if (target is null) { if (present) edit.Remove([change.Id]); return; }
        if (now is null) { if (!present) edit.Restore(change.Id, target); return; }
        if (!present) return;
        foreach (var key in now.Keys.Union(target.Keys))
            if (BoardEdit.Same(fields!.GetValueOrDefault(key), now.GetValueOrDefault(key))) edit.Set(change.Id, key, target.GetValueOrDefault(key));
    }

    /// <summary>The agent on the board, its cursor where it drew, for a while.</summary>
    async Task Here(CanvasRow row, long agentId, (double X, double Y)? at, IReadOnlyList<string> touched, string label)
    {
        var position = new JsonObject { ["label"] = label, ["selected"] = new JsonArray(touched.Take(50).Select(t => (JsonNode)t).ToArray()) };
        if (at is { } p)
        {
            position["pointer"] = new JsonArray(Math.Round(p.X), Math.Round(p.Y));
            position["board"] = new JsonObject { ["x"] = Math.Round(p.X - 480), ["y"] = Math.Round(p.Y - 320), ["w"] = 960, ["h"] = 640 };
        }
        var source = $"agent:{agentId}:{row.Id}";
        var where = JsonSerializer.SerializeToElement(position);
        var changed = presence.Where(source, agentId, row.ThreadId, row.ChannelId, $"{WhiteboardCanvas.Id}:{row.Id}", where, null);
        await Task.WhenAll(changed.Distinct().Select(t => rt.ToChannel(t.Channel, "canvas-presence", presence.Payload(t.Thread))));
        _ = Task.Delay(DocumentAgents.AgentStays).ContinueWith(async _ =>
        {
            if (presence.LeaveIfStill(source, where.GetRawText()) is { Count: > 0 } left)
                await Task.WhenAll(left.Select(t => rt.ToChannel(t.Channel, "canvas-presence", presence.Payload(t.Thread))));
        }, TaskScheduler.Default);
    }

    CanvasRow Board(long canvasId)
    {
        using var c = db.Open();
        var row = Canvases.Find(c, canvasId) ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
        if (row.Kind != WhiteboardCanvas.Id) throw new CanvasRefusedException(400, $"\"{row.Title}\" isn't a whiteboard.");
        if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so it can't change.");
        if (SharedDocuments.ArchivedRefusal(c, row) is { } archived) throw new CanvasRefusedException(409, archived);
        return row;
    }
}
