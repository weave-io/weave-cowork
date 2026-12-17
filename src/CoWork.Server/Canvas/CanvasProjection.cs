using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The canvas views, inline (in the transaction that appended the event, so a command reads its own writes and a person's tick is on everyone's
/// screen at once): Canvas state (<c>canvases</c>, and who changed what in <c>canvas_versions</c>) from a canvas's own stream, and Canvases in a
/// thread (<c>thread_canvases</c>) from it and from Artifacts' own events, ArtifactPublished and ArtifactRedacted, so an artifact is a canvas
/// without a second set of events. A canvas opened by an agent, and an artifact shown with open "canvas", is new for whoever started the
/// thread: <c>opens</c> and <c>fresh_at</c> say so, and the canvas host opens it. A shared kind's edits (DocumentEdited) build Shared documents
/// (a snapshot in <c>canvas_documents</c> and a tail in <c>document_updates</c>, <see cref="SharedDocuments"/>).
/// </summary>
public sealed class CanvasProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CanvasOpened":
            {
                var id = e.Long("canvasId"); var t = e.Long("threadId"); var ch = e.Long("channelId");
                var state = Raw(e, "state"); var title = e.Str("title") ?? "";
                x.Execute(@"INSERT INTO canvases(id, thread_id, channel_id, project_id, kind, key, title, input, state, version, status, opened_by, behalf, changed_by, created_at, updated_at, post_id)
                    VALUES (@id,@t,@ch,@pj,@kind,@key,@title,@input,@state,@v,'open',@by,@behalf,@by,@at,@at,@post)",
                    new { id, t, ch, pj = e.LongOrNull("projectId"), kind = e.Str("kind"), key = e.Str("key"), title, input = Raw(e, "input") ?? "{}", state, v = e.Version, by = e.ActorId, behalf = e.OnBehalfOf, at = e.OccurredAt, post = e.LongOrNull("postId") });
                Version(x, e, id, "opened", state);
                // opened from parts of a whiteboard (Turn into a Diagram or a Plan): where it came from, and on the board what they turned into
                if (e.Data.TryGetProperty("from", out var from) && from.ValueKind == JsonValueKind.Object)
                    x.Execute("INSERT OR REPLACE INTO canvases_made_from(canvas_id, board_id, parts, section) VALUES (@id,@board,@parts,@section)",
                        new { id, board = from.GetProperty("canvasId").GetInt64(), parts = from.GetProperty("parts").GetRawText(),
                            section = from.TryGetProperty("section", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null });
                x.Execute(@"INSERT INTO thread_canvases(thread_id, channel_id, kind, canvas_id, title, version, status, by_id, opens, fresh_at, created_at, updated_at, position)
                    VALUES (@t,@ch,@kind,@id,@title,@v,'open',@by,1,@pos,@at,@at,@pos)",
                    new { t, ch, kind = e.Str("kind"), id, title, v = e.Version, by = e.ActorId, pos = e.Position, at = e.OccurredAt });
                break;
            }
            case "CanvasStateChanged":
            {
                var id = e.Long("canvasId");
                var old = x.Scalar<string?>("SELECT state FROM canvases WHERE id=@id", new { id });
                var patch = e.Data.GetProperty("patch").GetRawText();
                var next = JsonPatch.Apply(old is null ? null : JsonNode.Parse(old), JsonNode.Parse(patch));
                x.Execute("UPDATE canvases SET state=@state, version=@v, changed_by=@by, changed_by_service=@service, updated_at=@at WHERE id=@id",
                    new { id, state = next?.ToJsonString(), v = e.Version, by = e.ActorId ?? 0, service = e.Str("service"), at = e.OccurredAt });
                Version(x, e, id, "changed", patch);
                Listed(x, e, id, "UPDATE thread_canvases SET version=@v, by_id=@by, updated_at=@at, position=@pos WHERE kind<>'artifact' AND canvas_id=@id");
                break;
            }
            case "DocumentEdited":
            {
                // a shared kind's edits: on its document's tail (folded into its snapshot now and then); the canvas moves to the stream's version,
                // and nothing else changes (its card and the thread's canvases wait for a named version: an edit every few seconds would make them churn)
                var id = e.Long("canvasId");
                SharedDocuments.Recorded(x, id, e.Version, e.Data.GetProperty("updates").EnumerateArray().Select(u => Convert.FromBase64String(u.GetString()!)).ToList(), e.OccurredAt);
                x.Execute("UPDATE canvases SET version=@v, changed_by=@by, changed_by_service=NULL, updated_at=@at WHERE id=@id", new { id, v = e.Version, by = e.ActorId ?? 0, at = e.OccurredAt });
                // who wrote what: the clients whose writing it carried first are its author's, or whoever wrote the text it started from (an
                // artifact's); the first author of a client keeps it
                var writer = e.LongOrNull("writtenBy") ?? e.ActorId ?? 0;
                // who edited it since it was last written back (the co-authors of its next commit); not its first text
                if (e.LongOrNull("writtenBy") is null && e.Version > 2 && e.ActorId is { } editor)
                    x.Execute("INSERT OR IGNORE INTO document_editors(canvas_id, member_id, first_at) VALUES (@id,@editor,@at)", new { id, editor, at = e.OccurredAt });
                if (e.Data.TryGetProperty("clients", out var clients))
                    foreach (var cl in clients.EnumerateArray())
                        x.Execute("INSERT OR IGNORE INTO document_authors(canvas_id, client_id, member_id) VALUES (@id,@client,@writer)", new { id, client = cl.GetInt64(), writer });
                // a whiteboard's step: an agent's Draw, kept for taking it back; or one taken back, or put back
                if (e.Data.TryGetProperty("step", out var step) && step.ValueKind == JsonValueKind.Object)
                    WhiteboardSteps.Apply(x, id, step, e);
                break;
            }
            case "DocumentVersionNamed":
            case "WhiteboardVersionNamed":
            {
                // a document's named version: its text then, to go back to; its card and the thread's canvases say it (a whiteboard's: its lines)
                var id = e.Long("canvasId");
                // a name on one of the canvas's versions: the stream version it was named at
                x.Execute(@"INSERT INTO document_versions(canvas_id, number, name, text, by_id, at, artifact_version, version) VALUES (@id,@n,@name,@text,@by,@at,@av,@v)",
                    new { id, n = e.Long("number"), name = e.Str("name"), text = e.Str("text"), by = e.ActorId ?? 0, at = e.OccurredAt, av = e.LongOrNull("artifactVersion"), v = e.Version });
                // the canvas is at the version it names, so a link or a quote may name it
                x.Execute("UPDATE canvases SET version=@v WHERE id=@id", new { id, v = e.Version });
                Listed(x, e, id, "UPDATE thread_canvases SET version=@v, by_id=@by, updated_at=@at, position=@pos WHERE kind<>'artifact' AND canvas_id=@id");
                break;
            }
            case "DocumentSourceOpened":
                x.Execute(@"INSERT OR REPLACE INTO document_sources(canvas_id, kind, connection_id, resource, ref, path, base_text, base_rev, title, url, fields, read_only)
                    VALUES (@id,@kind,@con,@res,@ref,@path,@text,@rev,@title,@url,@fields,@ro)",
                    new { id = e.Long("canvasId"), kind = e.Str("kind"), con = e.Long("connectionId"), res = e.Str("resource"), @ref = e.Str("ref"), path = e.Str("path"),
                        text = e.Str("text") ?? "", rev = e.Str("revision") ?? "", title = e.Str("title"), url = e.Str("url"),
                        fields = e.Data.TryGetProperty("fields", out var f) && f.ValueKind == System.Text.Json.JsonValueKind.Array ? f.GetRawText() : null,
                        ro = e.Data.TryGetProperty("readOnly", out var ro) && ro.ValueKind == System.Text.Json.JsonValueKind.True ? 1 : 0 });
                break;
            case "SourceChanged":
                x.Execute("UPDATE document_sources SET outside_rev=@rev, outside_text=@text, outside_at=@at, fields=COALESCE(@fields, fields) WHERE canvas_id=@id",
                    new { id = e.Long("canvasId"), rev = e.Str("revision"), text = e.Str("text"), at = e.OccurredAt,
                        fields = e.Data.TryGetProperty("fields", out var cf) && cf.ValueKind == System.Text.Json.JsonValueKind.Array ? cf.GetRawText() : null });
                break;
            case "SourceBroughtIn":
                x.Execute("UPDATE document_sources SET base_rev=@rev, base_text=@text, outside_rev=NULL, outside_text=NULL, outside_at=NULL WHERE canvas_id=@id",
                    new { id = e.Long("canvasId"), rev = e.Str("revision"), text = e.Str("text") ?? "" });
                break;
            case "CommitRequested":
                x.Execute("UPDATE document_sources SET requested_by=@by, requested_at=@at WHERE canvas_id=@id", new { id = e.Long("canvasId"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "DocumentWrittenBack":
            {
                // to the branch it came from: that's what the source holds now; to the thread's branch (a pull request): the source is as it was
                var id = e.Long("canvasId");
                if (e.Str("into") is null)
                    x.Execute("UPDATE document_sources SET base_rev=@rev, base_text=@text WHERE canvas_id=@id", new { id, rev = e.Str("revision"), text = e.Str("text") ?? "" });
                x.Execute(@"UPDATE document_sources SET write_ref=@branch, pull_request=COALESCE(@pr, pull_request), written_at=@at, written_commit=@commit,
                    requested_by=NULL, requested_at=NULL WHERE canvas_id=@id", new { id, branch = e.Str("branch"), pr = e.Str("pullRequest"), at = e.OccurredAt, commit = e.Str("commit") });
                x.Execute("DELETE FROM document_editors WHERE canvas_id=@id", new { id });
                break;
            }
            case "SuggestionMade":
                x.Execute(@"INSERT INTO document_suggestions(canvas_id, number, by_id, behalf, find, replace, before, after, note, status, at)
                    VALUES (@id,@n,@by,@behalf,@find,@replace,@before,@after,@note,'open',@at)",
                    new { id = e.Long("canvasId"), n = e.Long("number"), by = e.ActorId ?? 0, behalf = e.OnBehalfOf, find = e.Str("find"), replace = e.Str("replace"),
                        before = e.Str("before"), after = e.Str("after"), note = e.Str("note"), at = e.OccurredAt });
                break;
            case "SuggestionAccepted":
            case "SuggestionRejected":
                x.Execute("UPDATE document_suggestions SET status=@status, decided_by=@by, decided_at=@at WHERE canvas_id=@id AND number=@n",
                    new { id = e.Long("canvasId"), n = e.Long("number"), status = e.Type == "SuggestionAccepted" ? "accepted" : "rejected", by = e.ActorId, at = e.OccurredAt });
                break;
            case "DocumentWriterAllowed":
                x.Execute("INSERT OR IGNORE INTO document_writers(canvas_id, agent_id, allowed_by, at) VALUES (@id,@agent,@by,@at)",
                    new { id = e.Long("canvasId"), agent = e.Long("agentId"), by = e.ActorId ?? 0, at = e.OccurredAt });
                break;
            case "DocumentWriterDisallowed":
                x.Execute("DELETE FROM document_writers WHERE canvas_id=@id AND agent_id=@agent", new { id = e.Long("canvasId"), agent = e.Long("agentId") });
                break;
            case "CanvasClosed":
            {
                var id = e.Long("canvasId");
                x.Execute("UPDATE canvases SET status='closed', version=@v, changed_by=@by, updated_at=@at WHERE id=@id", new { id, v = e.Version, by = e.ActorId, at = e.OccurredAt });
                Version(x, e, id, "closed", null);
                Listed(x, e, id, "UPDATE thread_canvases SET status='closed', version=@v, by_id=@by, updated_at=@at, position=@pos WHERE kind<>'artifact' AND canvas_id=@id");
                break;
            }
            case "ArtifactPublished":
            {
                var id = e.Long("artifactId"); var opens = e.Str("open") == "canvas" ? 1 : 0;
                x.Execute(@"INSERT INTO thread_canvases(thread_id, channel_id, kind, canvas_id, title, version, status, by_id, opens, fresh_at, created_at, updated_at, position)
                    VALUES (@t,@ch,'artifact',@id,@title,@v,'shown',@by,@opens,@fresh,@at,@at,@pos)
                    ON CONFLICT(kind, canvas_id) DO UPDATE SET title=excluded.title, version=excluded.version, status='shown', by_id=excluded.by_id, opens=excluded.opens,
                      fresh_at=COALESCE(excluded.fresh_at, thread_canvases.fresh_at), updated_at=excluded.updated_at, position=excluded.position",
                    new { t = ThreadProjection.ThreadOf(e), ch = e.Long("channelId"), id, title = e.Str("title") ?? "", v = e.Long("version"), by = e.ActorId, opens,
                        fresh = opens == 1 ? e.Position : (long?)null, at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ArtifactRedacted":
            {
                // every version redacted: the artifact stays in the thread's canvases, as redacted
                var id = e.Long("artifactId");
                var left = x.Scalar<int>("SELECT COUNT(*) FROM artifact_versions WHERE artifact_id=@id AND redacted=0", new { id });
                x.Execute("UPDATE thread_canvases SET status=@status, updated_at=@at, position=@pos WHERE kind='artifact' AND canvas_id=@id",
                    new { id, status = left == 0 ? "redacted" : "shown", at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ChannelDeleted":
            {
                var ch = e.Long("channelId");
                x.Execute("DELETE FROM canvas_versions WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_updates WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM canvas_documents WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_authors WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_versions WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_suggestions WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_writers WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_sources WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM document_editors WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM whiteboard_steps WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM canvases_made_from WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch });
                x.Execute("DELETE FROM canvases WHERE channel_id=@ch", new { ch });
                x.Execute("DELETE FROM thread_canvases WHERE channel_id=@ch", new { ch });
                break;
            }
        }
    }

    static string? Raw(StoredEvent e, string name) =>
        e.Data.TryGetProperty(name, out var v) && v.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined) ? v.GetRawText() : null;

    static void Version(ProjectionContext x, StoredEvent e, long id, string change, string? body) =>
        x.Execute("INSERT INTO canvas_versions(canvas_id, version, change, body, by_id, behalf, at, by_service) VALUES (@id,@v,@change,@body,@by,@behalf,@at,@service)",
            new { id, v = e.Version, change, body, by = e.ActorId ?? 0, behalf = e.OnBehalfOf, at = e.OccurredAt, service = e.Str("service") });

    static void Listed(ProjectionContext x, StoredEvent e, long id, string sql) =>
        x.Execute(sql, new { id, v = e.Version, by = e.ActorId, at = e.OccurredAt, pos = e.Position });
}

/// <summary>
/// What each agent last read: from <c>CoworkToolCalled</c> for <c>cowork_canvas_read</c> and <c>cowork_board_read</c> (the canvas and the version it read), so reading a
/// canvas records nothing new and cowork_canvas_read can say what changed since. After the commit, from a checkpoint; the tool catches it up first.
/// </summary>
public sealed class CanvasReadProjection : IAsyncProjection
{
    public const string Tool = "cowork_canvas_read";
    public string Name => "canvas-reads";
    public string Title => "What each agent last read";
    public string[] Tables => ["canvas_reads"];

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        if (e.Type != "CoworkToolCalled" || e.Str("tool") is not (Tool or WhiteboardTools.ReadTool) || e.Bool("refused")) return;
        if (!e.Data.TryGetProperty("detail", out var d) || d.ValueKind != JsonValueKind.Object) return;
        if (!d.TryGetProperty("canvasId", out var id) || !d.TryGetProperty("version", out var v) || !d.TryGetProperty("kind", out var kind)) return;
        x.Execute(@"INSERT INTO canvas_reads(agent_id, kind, canvas_id, version, at) VALUES (@a,@kind,@id,@v,@at)
            ON CONFLICT(agent_id, kind, canvas_id) DO UPDATE SET version=excluded.version, at=excluded.at",
            new { a = e.Long("agentId"), kind = kind.GetString(), id = id.GetInt64(), v = v.GetInt32(), at = e.OccurredAt });
    }

    /// <summary>The version an agent last read of a canvas, or null if it never has.</summary>
    public static int? LastRead(Microsoft.Data.Sqlite.SqliteConnection c, long agentId, string kind, long canvasId) =>
        Dapper.SqlMapper.ExecuteScalar<int?>(c, "SELECT version FROM canvas_reads WHERE agent_id=@agentId AND kind=@kind AND canvas_id=@canvasId", new { agentId, kind, canvasId });
}
