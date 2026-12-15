using System.Text;

namespace CoWork.Server;

/// <summary>An artifact's version as a document's source (writing together, slice 1): saving the document as the artifact's next version. It
/// stays in Artifacts: the version is published as any other (ArtifactPublished, on the thread's stream), by the person who saved it, with the
/// artifact's other files as they were.</summary>
public sealed class DocumentArtifacts(ArtifactStore blobs)
{
    /// <summary>The most text an artifact saved from a document holds: as much as a document opens.</summary>
    public const int MaxText = DocumentCanvas.MaxSeedBytes;

    /// <summary>Stores <paramref name="text"/> as a file (pinned until <see cref="Release"/>), for <see cref="NextVersion"/>.</summary>
    public async Task<(string Sha, long Size)> Store(string text, CancellationToken ct = default)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxText) throw new CanvasRefusedException(400, $"That's {bytes.Length / 1024} KB; an artifact saved from a document holds at most {MaxText / 1024} KB.");
        return await blobs.Save(new MemoryStream(bytes), MaxText, ct);
    }

    public void Release(string sha) => blobs.Unpin([sha]);

    /// <summary>The artifact's next version, by <paramref name="person"/>: its entry file the stored text, its other files kept (ArtifactPublished,
    /// on the thread's stream). Decided inside the caller's append, so it's recorded with whatever else the caller records, or not at all.</summary>
    public static (NewEvent Event, int Version) NextVersion(IDecisionContext ctx, long artifactId, long person, string sha, long size)
    {
        var a = ctx.Query<Artifacts.ArtifactRow>("SELECT * FROM artifacts WHERE id=@artifactId", new { artifactId }).FirstOrDefault()
            ?? throw new CanvasRefusedException(404, "That artifact is gone.");
        var last = ctx.Query<Artifacts.VersionRow>("SELECT * FROM artifact_versions WHERE artifact_id=@artifactId AND version=@v", new { artifactId, v = a.Version }).First();
        var files = ctx.Query<Artifacts.FileRow>("SELECT path, sha256, size, type FROM artifact_files WHERE artifact_id=@artifactId AND version=@v", new { artifactId, v = a.Version })
            .Where(f => f.Path != last.Entry)
            .Select(f => new { path = f.Path, sha256 = f.Sha256, size = f.Size, type = f.Type })
            .Prepend(new { path = last.Entry, sha256 = sha, size, type = ArtifactKinds.ContentType(last.Entry) }).ToArray();
        var version = a.Version + 1;
        return (new NewEvent($"thread-{a.ThreadId}", "ArtifactPublished", new
        {
            artifactId, version, agentId = a.AgentId, channelId = a.ChannelId, projectId = a.ProjectId, path = a.Path, entry = last.Entry, title = a.Title,
            kind = ArtifactKinds.Kind(last.Entry), size = files.Sum(f => f.size), postId = ctx.NextId("posts"), open = "card", files,
        }, person), version);
    }
}
