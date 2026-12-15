using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A file sent with a message, as a post and a delivery carry it.</summary>
public sealed record PostFile(string Id, string Name, long Size, string Type);

/// <summary>
/// Files with a message (Conversation; everyday conversation, slice 10). A person uploads a file into a channel they see (FileUploaded, in
/// their person-{id} stream; the bytes go to the artifacts' content-addressed store, 25 MB at most), then sends it with a post. Whoever sees
/// the channel can download it; an agent the post is given to gets it in its workspace (its runner fetches it with its own token).
/// </summary>
public static class Files
{
    /// <summary>Images a browser may show in the page; anything else is downloaded, never shown (it could be a page of its own).</summary>
    static readonly HashSet<string> Inline = ["image/png", "image/jpeg", "image/gif", "image/webp"];

    public static List<PostFile> OfPost(SqliteConnection c, long postId) =>
        c.Query<PostFile>("SELECT id, name, size, type FROM files WHERE post_id=@postId ORDER BY created_at", new { postId }).ToList();

    /// <summary>A file's name as it can be written in a folder: no folders, nothing hidden, at most 120 characters.</summary>
    public static string SafeName(string name)
    {
        var n = Path.GetFileName(name.Replace('\\', '/')).Trim();
        n = new string(n.Select(ch => char.IsControl(ch) || Path.GetInvalidFileNameChars().Contains(ch) ? '-' : ch).ToArray()).TrimStart('.');
        if (n.Length == 0) n = "file";
        return n.Length > 120 ? n[..120] : n;
    }

    /// <summary>The line a delivery adds for the agent: where each file is in its workspace.</summary>
    public static string ForTheAgent(IReadOnlyList<PostFile> files) => files.Count == 0 ? "" :
        "\n\n[Attached, in your workspace: " + string.Join(", ", files.Select(f => $"attachments/{SafeName(f.Name)} ({Size(f.Size)})")) + "]";

    public static string Size(long bytes) => bytes < 1024 ? $"{bytes} B" : bytes < 1024 * 1024 ? $"{bytes / 1024} KB" : $"{bytes / 1024.0 / 1024:0.#} MB";

    public static void Map(WebApplication app, RouteGroupBuilder authed)
    {
        authed.MapPost("/channels/{id:long}/files", async (long id, HttpContext ctx, Db db, ArtifactStore blobs, IEventStore store) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                if (Q.Channel(c, id) is not { } ch || !Access.CanSee(c, id, me)) return Results.Json(new { error = "No such channel." }, statusCode: 404);
                if (ch.Kind == "voice") return Results.Json(new { error = "Voice channels have no posts." }, statusCode: 400);
            }
            if (!ctx.Request.HasFormContentType) return Results.Json(new { error = "Send the file as a form." }, statusCode: 400);
            var form = await ctx.Request.ReadFormAsync();
            if (form.Files.Count != 1) return Results.Json(new { error = "One file at a time." }, statusCode: 400);
            var file = form.Files[0];
            if (file.Length > ArtifactLimits.MaxBytes) return Results.Json(new { error = $"That file is over {ArtifactLimits.MaxBytes / 1024 / 1024} MB. Share a link to it instead." }, statusCode: 400);
            string sha; long size;
            try { await using var s = file.OpenReadStream(); (sha, size) = await blobs.Save(s, ArtifactLimits.MaxBytes, ctx.RequestAborted); }
            catch (InvalidDataException) { return Results.Json(new { error = $"That file is over {ArtifactLimits.MaxBytes / 1024 / 1024} MB. Share a link to it instead." }, statusCode: 400); }
            try
            {
                var fileId = "file-" + Guid.NewGuid().ToString("N")[..16];
                var name = SafeName(file.FileName);
                var type = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType.Split(';')[0].Trim().ToLowerInvariant();
                store.Append([new NewEvent($"person-{me}", "FileUploaded", new { fileId, channelId = id, name, size, type, sha256 = sha }, me)]);
                return Results.Ok(new PostFile(fileId, name, size, type));
            }
            finally { blobs.Unpin([sha]); }
        }).DisableAntiforgery();

        authed.MapGet("/files/{id}", (string id, HttpContext ctx, Db db, ArtifactStore blobs) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using var c = db.Open();
            var f = c.QueryFirstOrDefault<(string Name, string Type, string Sha256, long ChannelId, long? PostId, long UploaderId)>(
                "SELECT name, type, sha256, channel_id, post_id, uploader_id FROM files WHERE id=@id", new { id });
            if (f.Name is null || !Access.CanSee(c, f.ChannelId, me) || (f.PostId is null && f.UploaderId != me) || !blobs.Has(f.Sha256)) return Results.Json(new { error = "No such file." }, statusCode: 404);
            return Serve(ctx, blobs, f.Name, f.Type, f.Sha256);
        });

        // an agent's runner fetches a file of a post in its thread, to put it in the workspace
        app.MapGet("/api/runner/files/{id}", (string id, HttpContext ctx, Db db, ArtifactStore blobs) =>
        {
            using var c = db.Open();
            var who = Mcp.Authenticate(c, ctx.Request.Headers.Authorization.ToString(), ctx.Request.Headers["X-Cowork-Thread"].ToString());
            if (who is null) return Results.StatusCode(401);
            var f = c.QueryFirstOrDefault<(string Name, string Type, string Sha256, long? PostId)>("SELECT name, type, sha256, post_id FROM files WHERE id=@id", new { id });
            var inThread = f.PostId is { } p && c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE id=@p AND (id=@t OR thread_id=@t)", new { p, t = who.ThreadId }) > 0;
            if (f.Name is null || !inThread || !blobs.Has(f.Sha256)) return Results.Json(new { error = "No such file in this thread." }, statusCode: 404);
            return Results.File(blobs.PathOf(f.Sha256), "application/octet-stream", f.Name);
        });
    }

    static IResult Serve(HttpContext ctx, ArtifactStore blobs, string name, string type, string sha)
    {
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Inline.Contains(type) ? Results.File(blobs.PathOf(sha), type) : Results.File(blobs.PathOf(sha), "application/octet-stream", name);
    }
}

/// <summary>Files, inline: FileUploaded (a person's upload) and MessagePosted's files (which post sent them).</summary>
public sealed class FileProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "FileUploaded":
                x.Execute("INSERT OR IGNORE INTO files(id, uploader_id, channel_id, name, size, type, sha256, created_at) VALUES (@id,@by,@ch,@name,@size,@type,@sha,@at)",
                    new { id = e.Str("fileId"), by = e.ActorId, ch = e.Long("channelId"), name = e.Str("name"), size = e.Long("size"), type = e.Str("type"), sha = e.Str("sha256"), at = e.OccurredAt });
                break;
            case "MessagePosted" when e.Data.TryGetProperty("files", out var files) && files.ValueKind == System.Text.Json.JsonValueKind.Array:
                foreach (var f in files.EnumerateArray())
                    x.Execute("UPDATE files SET post_id=@post WHERE id=@id AND post_id IS NULL", new { post = e.Long("postId"), id = f.GetProperty("id").GetString() });
                break;
        }
    }
}
