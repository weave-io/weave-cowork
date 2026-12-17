using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The built-in Whiteboard kind (ideas/whiteboard, slice 1): an endless board people and agents draw on together, with sections, stickies,
/// shapes, arrows that follow their ends, text and pen strokes, drawn in the app. Its input is its name, which keys it in a thread (the same name
/// in a thread is the same whiteboard). Its state is shared, as a document's is (a Yjs document: <see cref="WhiteboardLayout"/> reads it, and
/// web/src/whiteboard/layout.md says how it's laid out); a new one is an empty board. Everyone who sees the thread sees it, and nobody else. In an
/// archived thread it is read only: nobody draws on it and none opens there (<see cref="IsReadOnly"/>).
/// </summary>
public sealed class WhiteboardCanvas : ISharedCanvasKind
{
    public const string Id = "whiteboard";
    public const int MaxName = 80;

    static readonly JsonObject Schema = (JsonObject)JsonNode.Parse($$"""
    {
      "type": "object",
      "properties": {
        "name": { "type": "string", "minLength": 1, "maxLength": {{MaxName}}, "description": "The whiteboard's name, like Retry flow. The same name in a thread is the same whiteboard." }
      },
      "required": ["name"]
    }
    """)!;

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Whiteboard",
        "An endless board people and agents draw on together: sections, stickies, shapes, arrows, text and pen strokes, with everyone's cursor. " +
        "Open one with {\"name\":\"Retry flow\"}; the same name in a thread opens the same whiteboard. Everyone who sees the thread can open it and draw on it.",
        CanvasKindDeclaration.BuiltIn, Schema, StateSchema: null, Actions: [], Viewers: [],
        Key: "/name", Summary: "Whiteboards people and agents draw on together", Shared: true);

    /// <summary>A name as it's kept: its spaces collapsed and trimmed.</summary>
    public static string NameOf(string? name) => System.Text.RegularExpressions.Regex.Replace(name ?? "", @"\s+", " ").Trim();

    public CanvasCheck CheckInput(JsonNode? input)
    {
        if (input is not JsonObject o || o["name"] is not JsonValue v || !v.TryGetValue<string>(out var name) || NameOf(name).Length == 0)
            return CanvasCheck.Refused("A whiteboard opens with its name, like {\"name\":\"Retry flow\"}.");
        if (NameOf(name).Length > MaxName) return CanvasCheck.Refused($"A whiteboard's name is at most {MaxName} characters.");
        return CanvasCheck.Fine;
    }

    public CanvasCheck CheckState(JsonNode? state) =>
        state is null ? CanvasCheck.Fine : CanvasCheck.Refused("A whiteboard's state is shared: it changes by edits.");

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"A whiteboard has no actions, so it can't {act.Action}."));

    public string Read(CanvasReading canvas) => $"\"{canvas.Title}\", a whiteboard, version {canvas.Version}.";

    public JsonNode? Normalize(JsonNode? input) =>
        input?.DeepClone() is JsonObject o ? new JsonObject { ["name"] = NameOf((string?)o["name"]) } : input;

    /// <summary>A new whiteboard is an empty board, named as asked. None opens in an archived thread: nothing changes there.</summary>
    public SharedSeed? Seed(IDecisionContext ctx, long threadId, JsonNode? input)
    {
        if (ThreadCommands.IsArchived(ctx, threadId)) throw new CanvasRefusedException(409, "This thread is archived, so nothing new opens in it: continue in a new thread.");
        return new SharedSeed([], NameOf((string?)input?["name"]));
    }

    /// <summary>Whether a whiteboard in this thread is read only: its thread is archived.</summary>
    public static bool IsReadOnly(Microsoft.Data.Sqlite.SqliteConnection c, long threadId) =>
        Dapper.SqlMapper.ExecuteScalar<long?>(c, "SELECT archived_at FROM threads WHERE root_id=@threadId", new { threadId }) is not null;
}

public sealed record OpenWhiteboardBody(string? Name);

/// <summary>Whiteboards for people: opening one in a thread by its name (an existing one by that name opens again).</summary>
public static class WhiteboardApi
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapPost("/threads/{id:long}/whiteboards", (long id, OpenWhiteboardBody b, HttpContext ctx, Db db, Canvases canvases) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                var channel = Dapper.SqlMapper.QueryFirstOrDefault<long?>(c, "SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Results.Json(new { error = "No such thread." }, statusCode: 404);
            }
            try
            {
                var r = canvases.Open(id, new CanvasActor(me), WhiteboardCanvas.Id, new JsonObject { ["name"] = b.Name }, WhiteboardCanvas.NameOf(b.Name));
                return Results.Ok(new { canvasId = r.CanvasId, kind = r.Kind, title = r.Title, version = r.Version, existing = r.Existing });
            }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });
    }
}
