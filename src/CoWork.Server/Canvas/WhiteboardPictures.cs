namespace CoWork.Server;

/// <summary>
/// Pictures a whiteboard brings into its thread (whiteboard slice 3, decisions 7 and 8), each an artifact of the board's thread published by the
/// person (ArtifactPublished, on the thread's stream, its card in the thread), so who sees it is the thread's rule: everyone who sees the thread,
/// and nobody else.
/// <list type="bullet">
/// <item>An <b>image</b> someone drops or pastes on the board: the board then holds a reference to it (an image part naming the artifact and its
/// version, web/src/whiteboard/layout.md), never the picture, so a few photos don't fill the board's shared state.</item>
/// <item>A <b>picture</b> of a section or a selection, Post to thread: a PNG made in the browser, as its export is.</item>
/// </list>
/// Only raster images (PNG, JPEG, GIF, WebP), told by their bytes and never by what the browser says they are; never SVG, which can carry script.
/// Nothing new comes from a board that's closed or in an archived thread.
/// </summary>
public sealed class WhiteboardPictures(Db db, IEventStore store, ArtifactStore blobs)
{
    /// <summary>The largest image a board takes.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;
    public const int MaxTitle = 160;

    /// <summary>What came onto the board or into the thread: the artifact, its version (always 1: each picture is an artifact of its own), its
    /// title and its file.</summary>
    public sealed record Shown(long ArtifactId, int Version, string Title, string Entry, string Type);

    /// <summary>Publishes an image (or a picture of the board) by <paramref name="person"/> in the board's thread. <paramref name="name"/> is the
    /// file's name (its extension is set from what the bytes are); <paramref name="title"/>, its card's, defaults to it.</summary>
    public async Task<Shown> Publish(long canvasId, long person, Stream bytes, string? name, string? title, CancellationToken ct = default)
    {
        CanvasRow row;
        using (var c = db.Open())
        {
            row = Canvases.Find(c, canvasId) is { Kind: WhiteboardCanvas.Id } r ? r : throw new CanvasRefusedException(404, $"There's no whiteboard {canvasId}.");
            if (Canvases.ArchivedRefusal(c, row) is { } archived) throw new CanvasRefusedException(409, archived);
        }
        if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so nothing new comes onto it.");
        string sha; long size;
        try { (sha, size) = await blobs.Save(bytes, MaxBytes, ct); }
        catch (InvalidDataException) { throw new CanvasRefusedException(400, $"That image is over {MaxBytes / 1024 / 1024} MB."); }
        try
        {
            var type = TypeOf(blobs.PathOf(sha)) ?? throw new CanvasRefusedException(400, "That isn't an image a board shows: a PNG, JPEG, GIF or WebP.");
            var entry = EntryName(name, type);
            var words = System.Text.RegularExpressions.Regex.Replace(title ?? "", @"\s+", " ").Trim();
            if (words.Length == 0) words = entry;
            if (words.Length > MaxTitle) words = words[..(MaxTitle - 1)].TrimEnd() + "…";
            long artifactId = 0;
            store.Append(ctx =>
            {
                var t = row.ThreadId;
                artifactId = ctx.NextId("artifacts");
                var projectId = ctx.Scalar<long?>("SELECT project_id FROM channels WHERE id=@ch", new { ch = row.ChannelId });
                // a path of its own: the same name pasted twice is two pictures, not two versions of one
                var path = $"whiteboard-{canvasId}/{artifactId}/{entry}";
                return [new NewEvent($"thread-{t}", "ArtifactPublished", new
                {
                    artifactId, version = 1, agentId = person, channelId = row.ChannelId, projectId, path, entry, title = words, kind = ArtifactKinds.Kind(entry), size,
                    postId = ctx.NextId("posts"), open = "card", whiteboard = canvasId,
                    files = new[] { new { path = entry, sha256 = sha, size, type } },
                }, person)];
            });
            return new Shown(artifactId, 1, words, entry, type);
        }
        finally { blobs.Unpin([sha]); }
    }

    /// <summary>What a file is by its first bytes: image/png, image/jpeg, image/gif or image/webp; null for anything else.</summary>
    public static string? TypeOf(string file)
    {
        Span<byte> head = stackalloc byte[12];
        using var f = File.OpenRead(file);
        var n = f.Read(head);
        return TypeOf(head[..n]);
    }

    public static string? TypeOf(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[..8].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) ? "image/png"
        : b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? "image/jpeg"
        : b.Length >= 6 && (b[..6].SequenceEqual("GIF87a"u8) || b[..6].SequenceEqual("GIF89a"u8)) ? "image/gif"
        : b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : null;

    static readonly Dictionary<string, string> Extension = new() { ["image/png"] = ".png", ["image/jpeg"] = ".jpg", ["image/gif"] = ".gif", ["image/webp"] = ".webp" };

    /// <summary>A safe file name with the extension its bytes say ("office whiteboard.jpg"; a pasted image with no name is "image.png").</summary>
    public static string EntryName(string? name, string type)
    {
        var safe = string.IsNullOrWhiteSpace(name) ? "image" : Files.SafeName(name);
        var stem = Path.GetFileNameWithoutExtension(safe).Replace(':', '-').Trim();
        if (stem.Length == 0) stem = "image";
        if (stem.Length > 100) stem = stem[..100];
        return stem + Extension[type];
    }
}
