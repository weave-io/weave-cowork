using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Custom emoji (Conversation; everyday conversation, slice 12): an admin adds a small image (PNG, GIF or WebP, 256 KB at most) with a name;
/// it reacts as ":name:", like any emoji. CustomEmojiAdded and CustomEmojiRemoved, in the server's stream; the bytes are in the artifacts store.
/// </summary>
public static partial class CustomEmoji
{
    public const long MostBytes = 256 * 1024;
    static readonly HashSet<string> Types = ["image/png", "image/gif", "image/webp"];
    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,31}$")] private static partial Regex NameRx();
    [GeneratedRegex("^:([a-z0-9][a-z0-9_-]{1,31}):$")] private static partial Regex ReactionRx();

    /// <summary>The custom emoji a reaction names (":shipit:"), if it is one and it exists.</summary>
    public static bool Exists(SqliteConnection c, string reaction) =>
        ReactionRx().Match(reaction) is { Success: true } m && c.ExecuteScalar<int>("SELECT COUNT(*) FROM custom_emoji WHERE name=@n", new { n = m.Groups[1].Value }) > 0;

    public static List<string> Names(SqliteConnection c) => c.Query<string>("SELECT name FROM custom_emoji ORDER BY name").ToList();

    public static void Map(RouteGroupBuilder authed)
    {
        authed.MapGet("/emoji/{name}", (string name, Db db, ArtifactStore blobs, HttpContext ctx) =>
        {
            using var c = db.Open();
            var e = c.QueryFirstOrDefault<(string Sha256, string Type)>("SELECT sha256, type FROM custom_emoji WHERE name=@name", new { name });
            if (e.Sha256 is null || !blobs.Has(e.Sha256)) return Results.Json(new { error = "No such emoji." }, statusCode: 404);
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.File(blobs.PathOf(e.Sha256), e.Type);
        });
        authed.MapPost("/emoji", async (HttpContext ctx, Db db, ArtifactStore blobs, IEventStore store, Realtime rt) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Results.Json(new { error = "Only an admin can add emoji." }, statusCode: 403);
            if (!ctx.Request.HasFormContentType) return Results.Json(new { error = "Send the image as a form." }, statusCode: 400);
            var form = await ctx.Request.ReadFormAsync();
            var name = form["name"].ToString().Trim().Trim(':').ToLowerInvariant();
            if (!NameRx().IsMatch(name)) return Results.Json(new { error = "A name is 2 to 32 lowercase letters, numbers, - and _." }, statusCode: 400);
            if (form.Files.Count != 1) return Results.Json(new { error = "Add one image." }, statusCode: 400);
            var file = form.Files[0];
            var type = (file.ContentType ?? "").Split(';')[0].Trim().ToLowerInvariant();
            if (!Types.Contains(type)) return Results.Json(new { error = "An emoji is a PNG, GIF or WebP image." }, statusCode: 400);
            if (file.Length > MostBytes) return Results.Json(new { error = "An emoji is 256 KB at most." }, statusCode: 400);
            using (var c = db.Open())
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM custom_emoji WHERE name=@name", new { name }) > 0) return Results.Json(new { error = $":{name}: is taken." }, statusCode: 409);
            string sha;
            await using (var s = file.OpenReadStream()) (sha, _) = await blobs.Save(s, MostBytes, ctx.RequestAborted);
            try { store.Append([new NewEvent("server", "CustomEmojiAdded", new { name, sha256 = sha, type }, me)]); }
            finally { blobs.Unpin([sha]); }
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { name });
        }).DisableAntiforgery();
        authed.MapDelete("/emoji/{name}", async (string name, HttpContext ctx, Db db, IEventStore store, Realtime rt) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                if (!Access.IsAdmin(c, me)) return Results.Json(new { error = "Only an admin can remove emoji." }, statusCode: 403);
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM custom_emoji WHERE name=@name", new { name }) == 0) return Results.Json(new { error = "No such emoji." }, statusCode: 404);
            }
            store.Append([new NewEvent("server", "CustomEmojiRemoved", new { name }, me)]);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });
    }
}

/// <summary>Custom emoji, inline: CustomEmojiAdded and CustomEmojiRemoved.</summary>
public sealed class CustomEmojiProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CustomEmojiAdded":
                x.Execute("INSERT OR REPLACE INTO custom_emoji(name, sha256, type, added_by, added_at) VALUES (@n,@sha,@type,@by,@at)",
                    new { n = e.Str("name"), sha = e.Str("sha256"), type = e.Str("type"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "CustomEmojiRemoved":
                x.Execute("DELETE FROM custom_emoji WHERE name=@n", new { n = e.Str("name") });
                break;
        }
    }
}
