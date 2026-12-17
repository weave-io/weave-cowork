using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A canvas command refused: nothing was recorded. <see cref="Status"/> is the HTTP status the API answers with (404: no such canvas,
/// 409: a stale version or an archived thread, 400: anything else); <see cref="Version"/> is the canvas's version now, when that's why.</summary>
public sealed class CanvasRefusedException(int status, string why, int? version = null) : Exception(why)
{
    public int Status { get; } = status;
    public int? Version { get; } = version;
    /// <summary>It was refused because someone changed the canvas since (a stale version): read it again and the same change may go through.</summary>
    public bool Stale { get; init; }
}

/// <summary>Who sends a canvas command: a person, an agent in its turn (for whoever it acts for), or a canvas service (<see cref="Service"/>, its
/// package's id), which isn't a member.</summary>
public sealed record CanvasActor(long MemberId, long? OnBehalfOf = null, string? Correlation = null, string? Service = null)
{
    public static CanvasActor OfService(string packageId) => new(0, Service: packageId);
    public long? Member => Service is null ? MemberId : null;
}

/// <summary>What Open canvas did: the canvas (a new one, or the one with the same key already open in the thread) and its version.</summary>
public sealed record CanvasOpenResult(long CanvasId, string Kind, string Title, int Version, bool Existing);

/// <summary>One canvas as Canvas state has it.</summary>
public sealed class CanvasRow
{
    public long Id { get; set; } public long ThreadId { get; set; } public long ChannelId { get; set; } public long? ProjectId { get; set; }
    public string Kind { get; set; } = ""; public string? Key { get; set; } public string Title { get; set; } = "";
    public string Input { get; set; } = "{}"; public string? State { get; set; } public int Version { get; set; } public string Status { get; set; } = "open";
    public long OpenedBy { get; set; } public long? Behalf { get; set; } public long ChangedBy { get; set; } public long CreatedAt { get; set; } public long UpdatedAt { get; set; }
    public string? ChangedByService { get; set; }
    public long? PostId { get; set; }
}

/// <summary>One version of a canvas: what changed (it opened with a state, a patch changed it, it closed), by whom, when.</summary>
public sealed class CanvasVersionRow
{
    public long CanvasId { get; set; } public int Version { get; set; } public string Change { get; set; } = ""; public string? Body { get; set; }
    public long ById { get; set; } public long? Behalf { get; set; } public long At { get; set; }
    /// <summary>A canvas service made it (its package's id), not a member.</summary>
    public string? ByService { get; set; }
}

/// <summary>
/// The commands on a canvas (docs/architecture/model/contexts/artifacts.c4, canvases). Each decides against Canvas state inside the append's
/// transaction and records the canvas's facts in its own stream, <c>canvas-{id}</c>, whose version is the canvas's version:
/// <list type="bullet">
/// <item>Open canvas: the kind is enabled in the thread's project and the input is valid for it; the same key in a thread is the same canvas, so
/// it records no second CanvasOpened. An artifact isn't opened here: cowork_show publishes it (ArtifactPublished).</item>
/// <item>Change canvas state: a JSON Patch with the version it expects (ExpectedVersion on the stream); the result must match the kind's state
/// schema and size. A stale one is refused (409) and nothing is recorded or overwritten.</item>
/// <item>Close canvas: it stays readable in its versions.</item>
/// </list>
/// In an archived thread none of them goes through (<see cref="ArchivedRefusal(IDecisionContext, CanvasRow)"/>), nor does anything else that
/// writes a canvas there: an action, a shared kind's edit.
/// Who may send them (sees the thread, is in a turn) is checked by the API and the tools before they're sent.
/// </summary>
public sealed class Canvases(IEventStore store, CanvasRegistry registry)
{
    public const int MaxTitle = 120;

    public static string Stream(long canvasId) => $"canvas-{canvasId}";

    /// <summary>Open canvas. <paramref name="from"/>: it is made from parts of a whiteboard in the same thread (Turn into a Diagram or a Plan), which
    /// the canvas then links back to; recorded only on a new canvas, never on one with the same key already open.</summary>
    public CanvasOpenResult Open(long threadId, CanvasActor by, string kind, JsonNode? input, string? title = null, JsonNode? state = null, CanvasMadeFrom? from = null)
    {
        var k = registry.Find(kind) ?? throw new CanvasRefusedException(400, $"There's no canvas kind called \"{kind}\". cowork_canvas_kinds lists the kinds this thread may open.");
        if (k is ArtifactCanvas) throw new CanvasRefusedException(400, "An artifact isn't opened as a canvas: write the file in your workspace and show it with cowork_show.");
        if (k.CheckInput(input) is { Ok: false } badInput) throw new CanvasRefusedException(400, badInput.Why!);
        // a workspace kind shows the opener's own workspace: the agent goes into its input, and so into its key
        var workspace = k as IWorkspaceCanvasKind;
        if (workspace is not null)
        {
            input = workspace.Stamp(input?.DeepClone() as JsonObject ?? new JsonObject(), by.MemberId);
        }
        if (k is ISharedCanvasKind normalizing) input = normalizing.Normalize(input);
        var key = k.Declaration.KeyOf(input);
        CanvasOpenResult? result = null;
        store.Append(ctx =>
        {
            var place = ctx.Query<(long Channel, long? Project)>("SELECT t.channel_id, ch.project_id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@threadId",
                new { threadId }).FirstOrDefault();
            if (place.Channel == 0) throw new CanvasRefusedException(404, "No such thread.");
            if (!CanvasKinds.Enabled(k.Declaration, CanvasKinds.Choices(ctx, place.Project)))
                throw new CanvasRefusedException(400, $"{k.Declaration.Label} isn't enabled in this thread's project. cowork_canvas_kinds lists the kinds it may open.");
            string? branch = null;
            if (workspace is not null)
            {
                var works = ctx.Query<(long Agent, string? Branch)>("SELECT agent_id, branch FROM thread_agents WHERE thread_id=@threadId AND agent_id=@a", new { threadId, a = by.MemberId });
                if (works.Count == 0) throw new CanvasRefusedException(400, $"Only an agent working in this thread opens {k.Declaration.Label}: it shows that agent's own workspace.");
                branch = works[0].Branch;
            }
            if (key is not null && ctx.Query<CanvasRow>("SELECT * FROM canvases WHERE thread_id=@threadId AND kind=@kind AND key=@key AND status='open' ORDER BY id LIMIT 1",
                    new { threadId, kind, key }).FirstOrDefault() is { } same)
            {
                result = new(same.Id, same.Kind, same.Title, same.Version, Existing: true);
                return [];
            }
            if (ThreadCommands.IsArchived(ctx, threadId)) throw new CanvasRefusedException(409, NothingOpensInAnArchivedThread);
            if (from is not null && ctx.Query<(string Kind, long Thread)>("SELECT kind, thread_id FROM canvases WHERE id=@id", new { id = from.CanvasId }).FirstOrDefault() is var board
                && (board.Kind != WhiteboardCanvas.Id || board.Thread != threadId))
                throw new CanvasRefusedException(400, $"There's no whiteboard {from.CanvasId} in this thread to make it from.");
            // a shared kind has no JSON state: it starts from what its source holds (an artifact's text, say), recorded as its first edit
            var shared = k as ISharedCanvasKind;
            if (shared is not null && state is not null) throw new CanvasRefusedException(400, $"{Cap(k.Declaration.ALabel)}'s state is shared: it starts from its input, not a state.");
            var seed = shared?.Seed(ctx, threadId, input);
            if (seed?.Input is { } filledIn) input = filledIn;
            var first = shared is not null ? null : state?.DeepClone() ?? k.Declaration.InitialState?.DeepClone();
            CheckState(k, first);
            var id = ctx.NextId("canvases");
            var postId = ctx.NextId("posts");          // its card in the thread (Conversation's thread view builds it from CanvasOpened)
            var named = Title(title) ?? (workspace is not null ? Title(workspace.TitleFor(input!, branch)) : Title(seed?.Title) ?? key) ?? k.Declaration.Label;
            var data = JsonSerializer.SerializeToNode(new
            {
                canvasId = id, threadId, channelId = place.Channel, projectId = place.Project, kind, key, title = named, postId,
                input = input?.DeepClone() ?? new JsonObject(), state = first,
            })!.AsObject();
            // made from parts of a whiteboard: the board, the parts' ids and the section they are or are in
            if (from is not null)
                data["from"] = new JsonObject { ["canvasId"] = from.CanvasId, ["parts"] = new JsonArray(from.Parts.Select(p => (JsonNode)p).ToArray()), ["section"] = from.Section };
            NewEvent opened = new(Stream(id), "CanvasOpened", data, by.MemberId, by.OnBehalfOf, by.Correlation, ExpectedVersion: 0);
            if (seed is not { State.Length: > 0 })
            {
                result = new(id, kind, named, 1, Existing: false);
                return [opened];
            }
            var edited = SharedDocuments.Edited(id, threadId, place.Channel, [seed.State], by, YjsStateVector.ClientsOf(seed.State), seed.WrittenBy);
            if (seed.Source is not { } source)
            {
                result = new(id, kind, named, 2, Existing: false);
                return [opened, edited];
            }
            // where it lives outside CoWork, and what it held when it was read (Documents behind their source)
            source["canvasId"] = id; source["threadId"] = threadId; source["channelId"] = place.Channel;
            result = new(id, kind, named, 3, Existing: false);
            return [opened, edited, new NewEvent(Stream(id), "DocumentSourceOpened", source, by.MemberId, by.OnBehalfOf, by.Correlation)];
        });
        return result!;
    }

    /// <summary>Changes a canvas's state by a JSON Patch, against the version the caller read. Returns the new version.</summary>
    public int ChangeState(long canvasId, CanvasActor by, JsonNode? patch, int ifVersion)
    {
        var version = 0;
        try
        {
            store.Append(ctx =>
            {
                var row = ctx.Query<CanvasRow>("SELECT * FROM canvases WHERE id=@canvasId", new { canvasId }).FirstOrDefault()
                    ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
                if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so it can't change.", row.Version);
                if (ArchivedRefusal(ctx, row) is { } archived) throw new CanvasRefusedException(409, archived, row.Version);
                var k = registry.Find(row.Kind) ?? throw new CanvasRefusedException(400, $"\"{row.Title}\" is a {row.Kind}, a kind this server no longer has.", row.Version);
                if (k.Declaration.Package is { Removed: true })
                    throw new CanvasRefusedException(400, $"{k.Declaration.Label} was removed from this server, so \"{row.Title}\" is read-only now.", row.Version);
                if (k.Declaration.Shared) throw new CanvasRefusedException(400, $"A {k.Declaration.Label.ToLowerInvariant()}'s state is shared: it changes by edits, not by a patch.", row.Version);
                if (k.Declaration.StateSchema is null) throw new CanvasRefusedException(400, $"A {k.Declaration.Label.ToLowerInvariant()} has no state to change.", row.Version);
                // a service kind's state is its service's to give: people and agents change it through its actions
                if (k is ServiceCanvas sk && by.Service != sk.PackageId)
                    throw new CanvasRefusedException(400, $"{Cap(k.Declaration.ALabel)}'s state comes from {k.Declaration.Service}: change it through its actions (cowork_canvas_act).", row.Version);
                if (row.Version != ifVersion)
                    throw new CanvasRefusedException(409, $"\"{row.Title}\" is at version {row.Version} now, not {ifVersion}: someone changed it since. Read it again and make the change against version {row.Version}.", row.Version) { Stale = true };
                JsonNode? next;
                try { next = JsonPatch.Apply(row.State is null ? null : JsonNode.Parse(row.State), patch); }
                catch (JsonPatchException e) { throw new CanvasRefusedException(400, e.Message, row.Version); }
                CheckState(k, next, row.Version);
                version = row.Version + 1;
                return [by.Service is { } service
                    ? new NewEvent(Stream(canvasId), "CanvasStateChanged", new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId, patch = patch!.DeepClone(), service },
                        null, null, null, ExpectedVersion: ifVersion)
                    : new NewEvent(Stream(canvasId), "CanvasStateChanged", new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId, patch = patch!.DeepClone() },
                        by.MemberId, by.OnBehalfOf, by.Correlation, ExpectedVersion: ifVersion)];
            });
        }
        catch (ConcurrencyException) { throw new CanvasRefusedException(409, "Someone changed it at the same moment. Read it again and make the change against its new version.") { Stale = true }; }
        return version;
    }

    public void Close(long canvasId, CanvasActor by)
    {
        store.Append(ctx =>
        {
            var row = ctx.Query<CanvasRow>("SELECT * FROM canvases WHERE id=@canvasId", new { canvasId }).FirstOrDefault()
                ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
            if (row.Status != "open") return [];
            if (ArchivedRefusal(ctx, row) is { } archived) throw new CanvasRefusedException(409, archived, row.Version);
            return [new NewEvent(Stream(canvasId), "CanvasClosed", new { canvasId, threadId = row.ThreadId, channelId = row.ChannelId }, by.MemberId, by.OnBehalfOf, by.Correlation)];
        });
    }

    static void CheckState(ICanvasKind k, JsonNode? state, int? version = null)
    {
        if (k.CheckState(state) is { Ok: false } bad) throw new CanvasRefusedException(400, bad.Why!, version);
        var max = Math.Min(k.Declaration.MaxStateBytes, CanvasKindDeclaration.MostStateBytes);
        var size = Encoding.UTF8.GetByteCount(state?.ToJsonString() ?? "null");
        if (size > max) throw new CanvasRefusedException(400, $"That makes its state {size / 1024} KB; a {k.Declaration.Label.ToLowerInvariant()} holds at most {max / 1024} KB.", version);
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    static string? Title(string? title)
    {
        var t = System.Text.RegularExpressions.Regex.Replace(title ?? "", @"\s+", " ").Trim();
        return t.Length == 0 ? null : t.Length > MaxTitle ? t[..MaxTitle].TrimEnd() + "…" : t;
    }

    // ---- an archived thread is read only ----

    public const string NothingOpensInAnArchivedThread = "This thread is archived, so nothing new opens in it: continue in a new thread.";

    /// <summary>Why a canvas can't be written because its thread is archived, or null when it isn't. An archived thread is read only and its
    /// history stays as it ended, so nothing writes a canvas in it, whatever its kind: no change to its state (a person's, an agent's, its canvas
    /// service's), no action, no close, no edit, suggestion or named version of a shared one. Every write to a canvas asks here (or, inside a
    /// decision, <see cref="ArchivedRefusal(IDecisionContext, CanvasRow)"/>): one rule.</summary>
    public static string? ArchivedRefusal(SqliteConnection c, CanvasRow row) => InArchivedThread(c, row.ThreadId) ? ReadOnlyWhenArchived(row) : null;

    /// <summary><see cref="ArchivedRefusal(SqliteConnection, CanvasRow)"/>, inside a command's decision.</summary>
    public static string? ArchivedRefusal(IDecisionContext ctx, CanvasRow row) => ThreadCommands.IsArchived(ctx, row.ThreadId) ? ReadOnlyWhenArchived(row) : null;

    /// <summary>Whether a thread is archived, so its canvases are read only (and say so: the canvas's <c>archived</c>).</summary>
    public static bool InArchivedThread(SqliteConnection c, long threadId) =>
        c.ExecuteScalar<long?>("SELECT archived_at FROM threads WHERE root_id=@threadId", new { threadId }) is not null;

    static string ReadOnlyWhenArchived(CanvasRow row) => $"\"{row.Title}\" is read only: its thread is archived.";

    // ---- reading Canvas state ----

    public static CanvasRow? Find(SqliteConnection c, long id) => c.QueryFirstOrDefault<CanvasRow>("SELECT * FROM canvases WHERE id=@id", new { id });

    public static IReadOnlyList<CanvasVersionRow> Versions(SqliteConnection c, long id) =>
        c.Query<CanvasVersionRow>("SELECT * FROM canvas_versions WHERE canvas_id=@id ORDER BY version", new { id }).ToList();

    /// <summary>The state a canvas had at a version: the state it opened with, and each patch up to that version.</summary>
    public static JsonNode? StateAt(IReadOnlyList<CanvasVersionRow> versions, int version)
    {
        JsonNode? state = null;
        foreach (var v in versions.TakeWhile(v => v.Version <= version))
            state = v.Change switch
            {
                "opened" => v.Body is null ? null : JsonNode.Parse(v.Body),
                "changed" => JsonPatch.Apply(state, JsonNode.Parse(v.Body!)),
                _ => state,
            };
        return state;
    }

    /// <summary>A patch, in words for an agent: one line per operation that changed something ("replace /steps/2/done: true"); a test changes
    /// nothing, so it's left out.</summary>
    public static IEnumerable<string> Describe(JsonNode? patch) =>
        (patch as JsonArray ?? []).OfType<JsonObject>().Where(op => (string?)op["op"] != "test").Select(op =>
        {
            var name = (string?)op["op"]; var path = (string?)op["path"];
            var value = op.ContainsKey("value") ? Short(op["value"]?.ToJsonString() ?? "null") : null;
            return name switch
            {
                "remove" => $"remove {path}",
                "move" or "copy" => $"{name} {(string?)op["from"]} to {path}",
                _ => $"{name} {path}: {value}",
            };
        });

    static string Short(string s) => s.Length > 160 ? s[..160] + "…" : s;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}
