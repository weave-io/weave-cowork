using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The built-in Whiteboard kind (ideas/whiteboard, slice 1): an endless board people and agents draw on together, with sections, stickies,
/// shapes, arrows that follow their ends, text and pen strokes, drawn in the app. Its input is its name, which keys it in a thread (the same name
/// in a thread is the same whiteboard). Its state is shared, as a document's is (a Yjs document: <see cref="WhiteboardLayout"/> reads it, and
/// web/src/whiteboard/layout.md says how it's laid out); a new one is an empty board. Everyone who sees the thread sees it, and nobody else. In an
/// archived thread it is read only, as every canvas there is: nobody draws on it and none opens there (<see cref="Canvases.ArchivedRefusal(Microsoft.Data.Sqlite.SqliteConnection, CanvasRow)"/>).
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

    public string Read(CanvasReading canvas) =>
        $"\"{canvas.Title}\", a whiteboard. Read it as board lines with cowork_board_read (who is on it and what changed too), and draw on it with cowork_board_draw.";

    public JsonNode? Normalize(JsonNode? input) =>
        input?.DeepClone() is JsonObject o ? new JsonObject { ["name"] = NameOf((string?)o["name"]) } : input;

    /// <summary>A new whiteboard is an empty board, named as asked. (None opens in an archived thread: Open canvas refuses it, for every kind.)</summary>
    public SharedSeed? Seed(IDecisionContext ctx, long threadId, JsonNode? input) => new([], NameOf((string?)input?["name"]));
}

public sealed record OpenWhiteboardBody(string? Name);

/// <summary>A whiteboard step as the app shows it: who drew it, what it did, and whether someone took it back.</summary>
public sealed record WhiteboardStepView(string Step, long AgentId, string Summary, long At, long? UndoneBy, long? UndoneAt);

/// <summary>Whiteboards for people: opening one in a thread by its name (an existing one by that name opens again).</summary>
public static class WhiteboardApi
{
    /// <summary>What GET /api/canvases/{id} says of a whiteboard (beside <c>archived</c>, which every shared kind says): its agents' latest steps, newest
    /// first, each part's words (its text, short, or what it is), for parts cited in the thread and quoted from the ask box, its named versions
    /// (slice 3), and what its parts turned into (slice 4). With an earlier <paramref name="version"/> (a stream version, named or one its edits were
    /// grouped into), the board as it was then: its shared state at that version, which the app shows read only.</summary>
    public static object Info(Microsoft.Data.Sqlite.SqliteConnection c, CanvasRow row, SharedDocuments? docs, int? version = null)
    {
        Dictionary<string, object>? parts = null;
        string? earlier = null;
        if (docs is not null)
            try
            {
                parts = WhiteboardLayout.Read(docs.Open(row.Id).State).ToDictionary(p => p.Id, p => (object)new { kind = p.Kind, label = WhiteboardTools.Label(p) });
                if (version is { } v && v >= 1 && v <= row.Version) earlier = Convert.ToBase64String(docs.StateAt(row.Id, v));
            }
            catch (EditRefusedException) { }
        return new
        {
            steps = WhiteboardSteps.Latest(c, row.Id, 5).Select(s => new WhiteboardStepView(s.Step, s.AgentId, s.Summary, s.At, s.UndoneBy, s.UndoneAt)),
            parts,
            versions = DocumentVersions.Of(c, row.Id).Select(n => new { number = n.Number, name = n.Name, by = n.ById, at = n.At, version = n.Version }),
            state = earlier,
            // what its parts turned into (Turn into a Diagram or a Plan): the canvases made from them, to go to
            turnedInto = MadeFrom.TurnedInto(c, row.Id),
        };
    }

    static async Task<IResult> Picture(long id, HttpContext ctx, Db db, WhiteboardPictures pictures, bool post)
    {
        var me = AppHub.MemberId(ctx.User);
        using (var c = db.Open())
            if (Canvases.Find(c, id) is not { Kind: WhiteboardCanvas.Id } row || !Access.CanSee(c, row.ChannelId, me)) return Results.Json(new { error = "No such whiteboard." }, statusCode: 404);
        if (!ctx.Request.HasFormContentType) return Results.Json(new { error = "Send the image as a form." }, statusCode: 400);
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        if (form.Files.Count != 1) return Results.Json(new { error = "One image at a time." }, statusCode: 400);
        var file = form.Files[0];
        if (file.Length > WhiteboardPictures.MaxBytes) return Results.Json(new { error = $"That image is over {WhiteboardPictures.MaxBytes / 1024 / 1024} MB." }, statusCode: 400);
        try
        {
            await using var s = file.OpenReadStream();
            var shown = await pictures.Publish(id, me, s, file.FileName, post ? form["title"].ToString() : null, ctx.RequestAborted);
            return Results.Ok(new { artifactId = shown.ArtifactId, version = shown.Version, title = shown.Title, entry = shown.Entry, type = shown.Type });
        }
        catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
    }

    public static void Map(RouteGroupBuilder api)
    {
        // Undo an agent's change, and Redo: anyone who sees the thread, for one step as a whole
        api.MapPost("/canvases/{id:long}/whiteboard/steps/{step}/{verb:regex(^(undo|redo)$)}", async (long id, string step, string verb, HttpContext ctx, Db db, WhiteboardAgents agents) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
                if (Canvases.Find(c, id) is not { } row || !Access.CanSee(c, row.ChannelId, me)) return Results.Json(new { error = "No such canvas." }, statusCode: 404);
            try { return Results.Ok(new { step, summary = await agents.Undo(id, step, me, redo: verb == "redo") }); }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });

        // an image dropped or pasted on the board, and a picture of a section or a selection posted to the thread: an artifact of the thread each,
        // by the person (WhiteboardPictures); the board then holds an image's reference, written by the browser like any part
        api.MapPost("/canvases/{id:long}/whiteboard/images", (long id, HttpContext ctx, Db db, WhiteboardPictures pictures) => Picture(id, ctx, db, pictures, post: false)).DisableAntiforgery();
        api.MapPost("/canvases/{id:long}/whiteboard/pictures", (long id, HttpContext ctx, Db db, WhiteboardPictures pictures) => Picture(id, ctx, db, pictures, post: true)).DisableAntiforgery();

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
