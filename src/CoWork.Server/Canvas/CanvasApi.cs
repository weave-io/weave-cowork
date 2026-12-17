using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public record CanvasPatchBody(JsonNode? Patch, int? IfVersion);
public record CanvasActionBody(JsonNode? Input);

/// <summary>
/// The canvas API (docs/architecture/model/contexts/artifacts.c4, canvasApi): routes to the canvas commands and views, each after checking that
/// the person sees the canvas's thread (a canvas they can't see is a 404, the same as one that doesn't exist). The author of a change is always
/// the caller. Live changes reach browsers on the live line as <c>canvas-updated</c> (<see cref="ThreadCanvases.Payload"/>).
/// </summary>
public static class CanvasApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        DocumentApi.Map(api);
        WhiteboardApi.Map(api);
        // the kinds this server has (to draw any canvas), or those a project's threads may open
        // the kinds this server has (to draw any canvas, a removed package's too), or those a project's threads may open (the Canvas kinds view)
        api.MapGet("/canvas-kinds", (long? projectId, HttpContext ctx, Db db, CanvasRegistry registry, CanvasKinds kinds) =>
        {
            if (projectId is not { } p) return Results.Ok(registry.All.Select(k => k.Declaration).OrderBy(d => d.Label, StringComparer.Ordinal).Select(Declaration));
            using var c = db.Open();
            if (!Access.CanSeeProject(c, p, AppHub.MemberId(ctx.User))) return Err(404, "No such project.");
            return Results.Ok(kinds.For(c, p).Select(Declaration));
        });
        api.MapGet("/threads/{id:long}/canvases", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
            if (channel is null || !Access.CanSee(c, channel.Value, AppHub.MemberId(ctx.User))) return Err(404, "No such thread.");
            return Results.Ok(ThreadCanvases.Of(c, id));
        });
        api.MapGet("/canvases/{id:long}", (long id, int? version, HttpContext ctx, Db db, CanvasRegistry registry, CanvasFrames frames, SharedDocuments docs) =>
        {
            using var c = db.Open();
            return View(c, id, AppHub.MemberId(ctx.User), version, registry, frames, docs) is { } view ? Results.Ok(view) : Err(404, "No such canvas.");
        });
        // the kinds' canvas services: whether each is online, for canvases of service kinds ("Waiting for forge-service")
        api.MapGet("/canvas-services", (Db db, CanvasRegistry registry) =>
        {
            using var c = db.Open();
            return Results.Ok(registry.All.Select(k => k.Declaration).Where(d => d.Service is not null)
                .Select(d => new { kind = d.Id, service = CanvasPackagesApi.Service(CanvasServices.Find(c, d.Package!.Id), d.Service!) }).ToList());
        });
        // a Changes canvas's body: live from the agent's runner (the Workspace view), not from its state
        api.MapGet("/canvases/{id:long}/changes", async (long id, HttpContext ctx, Db db, WorkspaceViews views) =>
        {
            CanvasRow? row;
            using (var c = db.Open()) row = Visible(c, id, AppHub.MemberId(ctx.User));
            if (row is null || row.Kind != ChangesCanvas.Id) return Err(404, "No such canvas.");
            var a = await views.Changes(row.ThreadId, row.OpenedBy);
            return Results.Ok(new { canvasId = id, changes = a.Changes, at = a.At, waitingFor = a.WaitingFor, problem = a.Problem });
        });
        // a Preview canvas's body: its address, signed for this person on the preview origin, and what the dev server answers now
        api.MapGet("/canvases/{id:long}/preview", async (long id, HttpContext ctx, Db db, Previews previews) =>
        {
            var me = AppHub.MemberId(ctx.User);
            CanvasRow? row;
            using (var c = db.Open()) row = Visible(c, id, me);
            if (row is null || Previews.TargetOf(row) is not { } t) return Err(404, "No such canvas.");
            var a = await previews.Look(t, me, ctx.Request);
            return Results.Ok(new { canvasId = id, port = t.Port, path = t.Path, address = row.Status == "open" ? a.Address : null, expires = a.Expires,
                status = a.Status, title = a.Title, waitingFor = a.WaitingFor, problem = a.Problem });
        });
        api.MapPatch("/canvases/{id:long}/state", (long id, CanvasPatchBody b, HttpContext ctx, Db db, Canvases canvases) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open()) if (Visible(c, id, me) is null) return Err(404, "No such canvas.");
            if (b.IfVersion is not { } ifVersion) return Err(400, "Say which version the change is against: ifVersion.");
            return Refusable(() => Results.Ok(new { version = canvases.ChangeState(id, new CanvasActor(me), b.Patch, ifVersion) }));
        });
        // Request action, as the person: it doesn't ask (asks are for agents); Run action sends it to its kind, and its outcome is in Actions to run
        api.MapPost("/canvases/{id:long}/actions/{name}", (long id, string name, CanvasActionBody? b, HttpContext ctx, Db db, CanvasActions actions) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open()) if (Visible(c, id, me) is null) return Err(404, "No such canvas.");
            return Refusable(() => Results.Ok(new { actionId = actions.Request(id, new CanvasActor(me), name, b?.Input).ActionId }));
        });
        api.MapGet("/canvases/{id:long}/actions/{actionId:long}", (long id, long actionId, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (Visible(c, id, AppHub.MemberId(ctx.User)) is null || CanvasActions.Find(c, actionId) is not { } a || a.CanvasId != id) return Err(404, "No such action.");
            return Results.Ok(new { actionId = a.Id, canvasId = a.CanvasId, action = a.Action, state = a.State, because = a.Because, outcome = a.Outcome, by = a.RequestedBy });
        });
        api.MapDelete("/canvases/{id:long}", (long id, HttpContext ctx, Db db, Canvases canvases) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open()) if (Visible(c, id, me) is null) return Err(404, "No such canvas.");
            return Refusable(() => { canvases.Close(id, new CanvasActor(me)); return Results.Ok(new { ok = true }); });
        });
    }

    /// <summary>Canvas state as the app reads it, for <paramref name="me"/>: the canvas at <paramref name="version"/> (default: its latest) and its
    /// versions, or null when there's no such canvas or this person doesn't see its thread. Read from one snapshot, so a change that commits
    /// meanwhile is on all of it or none of it (never a version the canvas says it doesn't have yet).</summary>
    public static object? View(SqliteConnection c, long id, long me, int? version, CanvasRegistry registry, CanvasFrames frames, SharedDocuments? docs = null) => Db.Snapshot(c, () =>
    {
        var row = Visible(c, id, me);
        if (row is null) return null;
        var versions = Canvases.Versions(c, id);
        var shown = version is { } v && v >= 1 && v <= row.Version ? v : row.Version;
        var at = versions.LastOrDefault(x => x.Version <= shown);
        var kind = registry.Find(row.Kind);
        var archived = Canvases.InArchivedThread(c, row.ThreadId);
        return new
        {
            id = row.Id, kind = row.Kind, threadId = row.ThreadId, channelId = row.ChannelId, title = row.Title, key = row.Key,
            input = JsonNode.Parse(row.Input), state = shown == row.Version ? (row.State is null ? null : JsonNode.Parse(row.State)) : Canvases.StateAt(versions, shown),
            version = shown, latest = row.Version, status = row.Status, openedBy = row.OpenedBy, behalf = row.Behalf, by = at?.ById ?? row.ChangedBy, at = at?.At ?? row.UpdatedAt,
            byService = (at is null ? row.ChangedByService : at.ByService) is { } made ? CanvasServices.NameOf(made) : null,
            versions = versions.Select(x => new { version = x.Version, change = x.Change, by = x.ById, behalf = x.Behalf, at = x.At, byService = x.ByService is { } s ? CanvasServices.NameOf(s) : null }).Reverse(),
            // its versions as people pick them (Canvas history): its changes grouped by quiet gaps, newest first; each shows the canvas at `to`
            history = CanvasHistory.Of(c, id).Select(h => new { from = h.From, to = h.To, start = h.Start, end = h.End, by = h.By, services = h.Services.Select(CanvasServices.NameOf) }),
            // a shared kind's canvas is written by edits (Edit document on the app hub), whatever version it's at
            can = new { write = row.Status == "open" && kind?.Declaration.Package is not { Removed: true }
                && !(kind is DocumentCanvas && DocumentCanvas.IsReadOnly(JsonNode.Parse(row.Input)))
                && !archived
                && (kind?.Declaration.Shared == true || shown == row.Version && kind?.Declaration.StateSchema is not null && kind is not ServiceCanvas) },
            shared = kind?.Declaration.Shared == true,
            removed = kind?.Declaration.Package is { Removed: true },
            // a frame kind's page, at a signed address on the artifact origin (30 minutes; asked for again before then)
            frame = kind is null ? null : frames.Address(kind.Declaration), postId = row.PostId,
            // a document's source, format and named versions, and the text of the version asked for (a stream version, named or not)
            // its thread is archived: read only, whatever its kind (the canvas says so, and why)
            archived,
            // made from parts of a whiteboard in the thread (Turn into a Diagram or a Plan): where it came from, to go back to
            from = MadeFrom.Of(c, row.Id),
            // a whiteboard's agents' latest steps (to undo one), and each part's words (for parts cited in the thread and quoted from the ask box)
            whiteboard = row.Kind == WhiteboardCanvas.Id ? WhiteboardApi.Info(c, row, docs, version) : null,
            document = row.Kind == DocumentCanvas.Id ? DocumentApi.Info(c, row, version, me, docs is null ? null : v => docs.StateAt(row.Id, v)) : null,
        };
    });

    static IResult Err(int status, string error, int? version = null) => Results.Json(new { error, version }, statusCode: status);

    static IResult Refusable(Func<IResult> run)
    {
        try { return run(); }
        catch (CanvasRefusedException e) { return Err(e.Status, e.Message, e.Version); }
    }

    /// <summary>The canvas if this person sees its thread's channel, else null.</summary>
    static CanvasRow? Visible(SqliteConnection c, long id, long me) => Canvases.Find(c, id) is { } row && Access.CanSee(c, row.ChannelId, me) ? row : null;

    /// <summary>A kind's declaration as the web app's kind registry and agents read it.</summary>
    public static object Declaration(CanvasKindDeclaration d) => new
    {
        id = d.Id, label = d.Label, description = d.Description, drawn = d.Drawn, inputSchema = d.InputSchema, stateSchema = d.StateSchema, key = d.Key, service = d.Service,
        maxStateBytes = d.StateSchema is null ? (int?)null : d.MaxStateBytes,
        summary = d.Summary, shared = d.Shared,
        package = d.Package is { } p ? new { id = p.Id, version = p.Version, shipsWithCoWork = p.ShipsWithCoWork, publisher = p.Publisher, reads = p.Reading, removed = p.Removed } : null,
        actions = d.Actions.Select(a => new { name = a.Name, description = a.Description, inputSchema = a.InputSchema, asks = a.Asks }),
        viewers = d.Viewers.Select(v => new { id = v.Id, words = v.Words, extensions = v.Extensions }),
    };
}

/// <summary>The Canvases in a thread view as the app reads it: each canvas the thread shows (artifacts included), and who it opens for by itself.</summary>
public static class ThreadCanvases
{
    public sealed class Row
    {
        public long Id { get; set; } public long ThreadId { get; set; } public long ChannelId { get; set; } public string Kind { get; set; } = ""; public long CanvasId { get; set; }
        public string Title { get; set; } = ""; public int Version { get; set; } public string Status { get; set; } = ""; public long? ById { get; set; }
        public bool Opens { get; set; } public long? FreshAt { get; set; } public long CreatedAt { get; set; } public long UpdatedAt { get; set; } public long Position { get; set; }
    }

    public static IEnumerable<object> Of(SqliteConnection c, long threadId) =>
        c.Query<Row>("SELECT * FROM thread_canvases WHERE thread_id=@threadId ORDER BY created_at, id", new { threadId }).Select(r => Dto(c, r, r.Position, live: false)).ToList();

    /// <summary>The live message for one canvas in a thread: <c>fresh</c> when the event at <paramref name="at"/> made it new for whoever started
    /// the thread (<c>opensFor</c>), whose canvas host then opens it.</summary>
    /// <param name="live">False when a browser catches up after a reconnect: then nothing is new any more, and nothing opens by itself.</param>
    public static object? Payload(SqliteConnection c, long rowId, long at, bool live = true) =>
        c.QueryFirstOrDefault<Row>("SELECT * FROM thread_canvases WHERE id=@rowId", new { rowId }) is { } r ? Dto(c, r, at, live) : null;

    /// <summary>The row of a canvas of a kind (an artifact's by its id), for the live line.</summary>
    public static long? RowOf(SqliteConnection c, string kind, long canvasId) =>
        c.ExecuteScalar<long?>("SELECT id FROM thread_canvases WHERE kind=@kind AND canvas_id=@canvasId", new { kind, canvasId });

    static object Dto(SqliteConnection c, Row r, long at, bool live)
    {
        var startedBy = r.Opens ? c.ExecuteScalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t = r.ThreadId }) : null;
        return new
        {
            kind = r.Kind, id = r.CanvasId, threadId = r.ThreadId, channelId = r.ChannelId, title = r.Title, version = r.Version, status = r.Status, by = r.ById,
            opensFor = startedBy, fresh = live && r.FreshAt == at, createdAt = r.CreatedAt, updatedAt = r.UpdatedAt, at,
        };
    }
}
