using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public sealed record OpenDocumentBody(string? Title, JsonObject? Input);
public sealed record NameVersionBody(string? Name);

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
        api.MapPost("/threads/{id:long}/documents", (long id, OpenDocumentBody b, HttpContext ctx, Db db, Canvases canvases) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                var channel = c.QueryFirstOrDefault<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Results.Json(new { error = "No such thread." }, statusCode: 404);
            }
            try
            {
                var r = canvases.Open(id, new CanvasActor(me), DocumentCanvas.Id, b.Input ?? new JsonObject { ["source"] = new JsonObject { ["kind"] = "cowork" } }, b.Title);
                return Results.Ok(new { canvasId = r.CanvasId, kind = r.Kind, title = r.Title, version = r.Version, existing = r.Existing });
            }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });

        api.MapPost("/canvases/{id:long}/versions", async (long id, NameVersionBody b, HttpContext ctx, Db db, DocumentVersions versions) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
                if (Canvases.Find(c, id) is not { } row || !Access.CanSee(c, row.ChannelId, me)) return Results.Json(new { error = "No such canvas." }, statusCode: 404);
                else if (row.Kind != DocumentCanvas.Id) return Results.Json(new { error = $"\"{row.Title}\" isn't a document: its versions come with its changes." }, statusCode: 400);
            try
            {
                var named = await versions.Name(id, me, b.Name, ctx.RequestAborted);
                return Results.Ok(new { number = named.Number, name = named.Name, artifactVersion = named.ArtifactVersion });
            }
            catch (CanvasRefusedException e) { return Results.Json(new { error = e.Message }, statusCode: e.Status); }
        });
    }

    /// <summary>What the canvas's view says about a document: its source (an artifact's path, title and the version it was opened from), format and
    /// language, named versions, and the text of the named version <paramref name="named"/> when it's asked for.</summary>
    public static object Info(SqliteConnection c, CanvasRow row, int? named)
    {
        var input = JsonNode.Parse(row.Input) as JsonObject;
        var source = input?["source"] as JsonObject;
        object src = (string?)source?["kind"] == "artifact" && (long?)source["artifact"] is { } artifactId
            && c.QueryFirstOrDefault<(string Path, string Title, int Version)>("SELECT path, title, version FROM artifacts WHERE id=@artifactId", new { artifactId }) is { Path: not null } a
            ? new { kind = "artifact", artifactId, version = (int?)source["version"] ?? a.Version, latest = a.Version, path = a.Path, title = a.Title }
            : new { kind = "cowork" };
        var versions = DocumentVersions.Of(c, row.Id);
        return new
        {
            source = src, format = DocumentCanvas.Format(input), language = (string?)input?["language"],
            versions = versions.Select(v => new { number = v.Number, name = v.Name, by = v.ById, at = v.At, artifactVersion = v.ArtifactVersion }),
            writers = Array.Empty<long>(),
            text = named is { } n ? versions.FirstOrDefault(v => v.Number == n)?.Text : null,
        };
    }
}
