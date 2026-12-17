using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public sealed record OpenDocumentBody(string? Title, JsonObject? Input);
public sealed record NameVersionBody(string? Name);
public sealed record LetWriteBody(bool Allowed);
public sealed record SuggestBody(string? Find, string? Replace, string? Before, string? After);

/// <summary>
/// Documents for people (writing together, slice 1): opening one in a thread (Open canvas, of the Document kind, by a person who sees the thread:
/// a new document in CoWork, from Markdown or code they give, or an artifact's version in the thread), naming a version, and what the canvas's
/// view says about a document (its source, its format, its named versions; a named version's text when one is asked for). Writing in it is the
/// app hub's (OpenDocument, Edit).
/// </summary>
public static class DocumentApi
{
    public static void Map(RouteGroupBuilder api)
    {
        MapAgents(api);
        MapSources(api);
        api.MapPost("/threads/{id:long}/documents", async (long id, OpenDocumentBody b, HttpContext ctx, Db db, Canvases canvases, DocumentSources sources) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                var channel = c.QueryFirstOrDefault<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Results.Json(new { error = "No such thread." }, statusCode: 404);
            }
            try
            {
                // a source outside CoWork is read first, through the project's connection
                var input = await sources.Prepare(id, b.Input ?? new JsonObject { ["source"] = new JsonObject { ["kind"] = "cowork" } }, ctx.RequestAborted);
                var r = canvases.Open(id, new CanvasActor(me), DocumentCanvas.Id, input, b.Title);
                return Results.Ok(new { canvasId = r.CanvasId, kind = r.Kind, title = r.Title, version = r.Version, existing = r.Existing });
            }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });

        api.MapPost("/canvases/{id:long}/versions", async (long id, NameVersionBody b, HttpContext ctx, Db db, DocumentVersions versions) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
                if (Canvases.Find(c, id) is not { } row || !Access.CanSee(c, row.ChannelId, me)) return Results.Json(new { error = "No such canvas." }, statusCode: 404);
                else if (row.Kind is not (DocumentCanvas.Id or WhiteboardCanvas.Id)) return Results.Json(new { error = $"\"{row.Title}\" isn't a document or a whiteboard: its versions come with its changes." }, statusCode: 400);
            try
            {
                var named = await versions.Name(id, me, b.Name, ctx.RequestAborted);
                return Results.Ok(new { number = named.Number, name = named.Name, artifactVersion = named.ArtifactVersion, version = named.Version });
            }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });
    }

    /// <summary>A person's answer to an agent in a document: accept or reject its suggestion, or let it write directly (or take that back).</summary>
    static void MapSources(RouteGroupBuilder api)
    {
        IResult? NotSeen(HttpContext ctx, Db db, long id, out long me)
        {
            me = AppHub.MemberId(ctx.User);
            using var c = db.Open();
            return Canvases.Find(c, id) is { } row && Access.CanSee(c, row.ChannelId, me) ? null : Results.Json(new { error = "No such canvas." }, statusCode: 404);
        }
        static IResult Refused(CanvasRefusedException e) => Results.Json(new { error = e.Message }, statusCode: e.Status);
        api.MapPost("/canvases/{id:long}/source/check", async (long id, HttpContext ctx, Db db, DocumentSources sources) =>
        {
            if (NotSeen(ctx, db, id, out _) is { } no) return no;
            try { return Results.Ok(new { changed = await sources.CheckNow(id, ctx.RequestAborted) }); }
            catch (CanvasRefusedException e) { return Refused(e); }
            catch (ConnectionException e) { return Results.Json(new { error = e.Message }, statusCode: 502); }
        });
        api.MapPost("/canvases/{id:long}/source/bring-in", async (long id, HttpContext ctx, Db db, DocumentSources sources) =>
        {
            if (NotSeen(ctx, db, id, out var me) is { } no) return no;
            try { var (landed, missed) = await sources.BringIn(id, me); return Results.Ok(new { landed, missed }); }
            catch (CanvasRefusedException e) { return Refused(e); }
        });
        api.MapPost("/canvases/{id:long}/source/commit", async (long id, HttpContext ctx, Db db, DocumentSources sources) =>
        {
            if (NotSeen(ctx, db, id, out var me) is { } no) return no;
            try
            {
                var w = await sources.Commit(id, me, ctx.RequestAborted);
                return Results.Ok(new { outcome = w.Outcome, branch = w.Branch, commit = w.Commit, pullRequest = w.PullRequest, number = w.Number });
            }
            catch (CanvasRefusedException e) { return Refused(e); }
        });
        // the services a document may open from by an id (an issue, a page): each live connection whose kind opens documents
        api.MapGet("/threads/{id:long}/document-services", (long id, HttpContext ctx, Db db, ConnectionKinds kinds) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using var c = db.Open();
            var channel = c.QueryFirstOrDefault<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
            if (channel is null || !Access.CanSee(c, channel.Value, me)) return Results.Json(new { error = "No such thread." }, statusCode: 404);
            var list = ConnectionKinds.Live(c).Select(con => kinds.Find(con.Kind)).OfType<IConnectionKind>().DistinctBy(k => k.Id)
                .Where(k => k is IOutsideDocuments).Select(k => new
                {
                    service = k.Id, name = k.Name,
                    kinds = ((IOutsideDocuments)k).DocumentKinds.Select(d => new { kind = d.Kind, noun = d.Noun, example = d.Example, writes = d.Writes }),
                }).ToList();
            return Results.Ok(list);
        });
        // the repositories a document may open from: the project's own (its standing access)
        api.MapGet("/threads/{id:long}/repositories", (long id, HttpContext ctx, Db db) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using var c = db.Open();
            var place = c.QueryFirstOrDefault<(long Channel, long? Project)>("SELECT t.channel_id, ch.project_id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@id", new { id });
            if (place.Channel == 0 || !Access.CanSee(c, place.Channel, me)) return Results.Json(new { error = "No such thread." }, statusCode: 404);
            var repos = place.Project is null ? [] : c.Query<(string Host, string Resource)>("SELECT host, resource FROM standing_access WHERE project_id=@p ORDER BY resource", new { p = place.Project })
                .Select(r => new { host = r.Host, repository = r.Resource }).ToList();
            return Results.Ok(repos);
        });
    }

    static void MapAgents(RouteGroupBuilder api)
    {
        IResult? Refused(HttpContext ctx, Db db, long id, out long me)
        {
            me = AppHub.MemberId(ctx.User);
            using var c = db.Open();
            return Canvases.Find(c, id) is { } row && Access.CanSee(c, row.ChannelId, me) ? null : Results.Json(new { error = "No such canvas." }, statusCode: 404);
        }
        static async Task<IResult> Run(Func<Task> act)
        {
            try { await act(); return Results.Ok(new { ok = true }); }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        }
        // a person's suggestion, from their suggesting mode
        api.MapPost("/canvases/{id:long}/suggestions", async (long id, SuggestBody b, HttpContext ctx, Db db, DocumentAgents agents) =>
        {
            if (Refused(ctx, db, id, out var me) is { } no) return no;
            var args = new System.Text.Json.Nodes.JsonObject { ["find"] = b.Find, ["replace"] = b.Replace, ["before"] = b.Before, ["after"] = b.After };
            if (QuotedChange.From(args, out var why) is not { } change) return Results.Json(new { error = why }, statusCode: 400);
            try { return await Task.FromResult(Results.Ok(new { number = agents.SuggestAsPerson(id, me, change) })); }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });
        api.MapPost("/canvases/{id:long}/suggestions/{number:int}/accept", async (long id, int number, HttpContext ctx, Db db, DocumentAgents agents) =>
            Refused(ctx, db, id, out var me) ?? await Run(() => agents.Accept(id, number, me)));
        api.MapPost("/canvases/{id:long}/suggestions/{number:int}/reject", async (long id, int number, HttpContext ctx, Db db, DocumentAgents agents) =>
            Refused(ctx, db, id, out var me) ?? await Run(() => { agents.Reject(id, number, me); return Task.CompletedTask; }));
        api.MapPut("/canvases/{id:long}/writers/{agentId:long}", async (long id, long agentId, LetWriteBody b, HttpContext ctx, Db db, DocumentAgents agents) =>
            Refused(ctx, db, id, out var me) ?? await Run(() => { agents.LetWrite(id, agentId, b.Allowed, me); return Task.CompletedTask; }));
    }

    /// <summary>What the canvas's view says about a document: its source (an artifact's path, title and the version it was opened from), format and
    /// language, named versions (each a name on one of the canvas's versions), the agents let write directly, its open suggestions, and, when an
    /// earlier version is asked for (<paramref name="version"/>, a stream version), its text then: a named version's as it was named, any other's
    /// from the edits recorded up to it (<paramref name="stateAt"/>: SharedDocuments.StateAt).</summary>
    public static object Info(SqliteConnection c, CanvasRow row, int? version, long me = 0, Func<int, byte[]>? stateAt = null)
    {
        var input = JsonNode.Parse(row.Input) as JsonObject;
        var source = input?["source"] as JsonObject;
        object src = (string?)source?["kind"] == "artifact" && (long?)source["artifact"] is { } artifactId
            && c.QueryFirstOrDefault<(string Path, string Title, int Version)>("SELECT path, title, version FROM artifacts WHERE id=@artifactId", new { artifactId }) is { Path: not null } a
            ? new { kind = "artifact", artifactId, version = (int?)source["version"] ?? a.Version, latest = a.Version, path = a.Path, title = a.Title }
            : (string?)source?["kind"] == "repository" && DocumentSources.Row(c, row.Id) is { } s
            ? new
            {
                kind = "repository", repository = s.Resource, branch = s.Ref, path = s.Path, revision = s.BaseRev,
                // a newer revision seen outside, not brought in yet: what changed, by lines
                outside = s.OutsideRev is null ? null : new
                {
                    revision = s.OutsideRev, at = s.OutsideAt,
                    changes = DocumentMerge.Diff(s.BaseText, s.OutsideText ?? "").Select(h => new { was = DocumentMerge.Lines(s.BaseText)[h.Start..h.End], now = h.Lines }),
                },
                editors = c.Query<long>("SELECT member_id FROM document_editors WHERE canvas_id=@id ORDER BY first_at", new { id = row.Id }),
                written = s.WrittenAt is null ? null : new { branch = s.WriteRef, commit = s.WrittenCommit, at = s.WrittenAt, pullRequest = s.PullRequest },
                requestedBy = s.RequestedBy,
                standing = row.ProjectId is { } p && c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@p AND resource=@r COLLATE NOCASE", new { p, r = s.Resource }) > 0,
                // whoever may answer a request to commit: a lead of the project, or an admin
                lead = row.ProjectId is { } lp && Access.IsLead(c, lp, me) || Access.IsAdmin(c, me),
            }
            : (string?)source?["kind"] is "issue" or "page" && DocumentSources.Row(c, row.Id) is { } o
            ? new
            {
                kind = o.Kind, service = (string?)source!["service"], serviceName = (string?)source["serviceName"] ?? (string?)source["service"], id = o.Path, title = o.Title, url = o.Url, readOnly = o.ReadOnly,
                fields = o.Fields is null ? null : JsonNode.Parse(o.Fields),
                outside = o.OutsideRev is null ? null : new
                {
                    revision = o.OutsideRev, at = o.OutsideAt,
                    changes = DocumentMerge.Diff(o.BaseText, o.OutsideText ?? "").Select(h => new { was = DocumentMerge.Lines(o.BaseText)[h.Start..h.End], now = h.Lines }),
                },
                editors = c.Query<long>("SELECT member_id FROM document_editors WHERE canvas_id=@id ORDER BY first_at", new { id = row.Id }),
                written = o.WrittenAt is null ? null : new { branch = (string?)null, commit = (string?)null, at = o.WrittenAt, pullRequest = (string?)null },
                requestedBy = o.RequestedBy,
                // the project may write there: a tool's resource with "Agents may write", or a repository it has
                standing = !o.ReadOnly && row.ProjectId is { } sp && (c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_tools WHERE project_id=@sp AND connection_id=@con AND resource=@res AND writes=1",
                    new { sp, con = o.ConnectionId, res = o.Resource }) > 0
                    || c.ExecuteScalar<int>("SELECT COUNT(*) FROM standing_access WHERE project_id=@sp AND resource=@res COLLATE NOCASE", new { sp, res = o.Resource }) > 0),
                lead = row.ProjectId is { } olp && Access.IsLead(c, olp, me) || Access.IsAdmin(c, me),
            }
            : (object)new { kind = "cowork" };
        var versions = DocumentVersions.Of(c, row.Id);
        var format = DocumentCanvas.Format(input);
        string? text = null;
        if (version is { } v && v >= 1 && v <= row.Version)
            text = versions.FirstOrDefault(n => n.Version == v)?.Text ?? (stateAt is null ? null : TextOf(stateAt(v), format));
        return new
        {
            source = src, format, language = (string?)input?["language"],
            versions = versions.Select(n => new { number = n.Number, name = n.Name, by = n.ById, at = n.At, artifactVersion = n.ArtifactVersion, version = n.Version }),
            writers = DocumentAgents.Writers(c, row.Id),
            suggestions = DocumentAgents.Open(c, row.Id).Select(x => new { number = x.Number, by = x.ById, find = x.Find, replace = x.Replace, before = x.Before, after = x.After, at = x.At }),
            text,
        };
    }

    static string TextOf(byte[] state, string format) => format == "code" ? DocumentText.Code(state) : DocumentText.Markdown(state);
}
