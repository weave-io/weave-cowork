using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Viewers from canvas packages (mockups/cowork/canvas-plan.html, section 05: fileTypes): a package that declares <c>fileTypes</c> is the viewer
/// for artifacts with those extensions, in the projects where it's on (the Canvas kinds view). It draws the file in its own page, in the same
/// sandboxed frame as its kind; the canvas host hands it the file's text when it connects, which is why such a package must say it
/// <c>reads</c> artifacts. A file type CoWork shows itself (a page, a document, an image …) stays with CoWork's own viewer.
/// </summary>
public sealed class PackageViewers(CanvasRegistry registry, ArtifactSigner signer, ArtifactOptions opts)
{
    public sealed record Viewer(string Kind, string Label, string? Frame);

    /// <summary>The package viewer for a file at <paramref name="path"/> in a project, or null when CoWork's own viewer draws it.</summary>
    public Viewer? For(SqliteConnection c, long? projectId, string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext.Length == 0 || ArtifactCanvas.ViewerFor(path) != ArtifactCanvas.File) return null;
        var choices = CanvasKinds.Choices(c, projectId);
        var kind = registry.All.Select(k => k.Declaration)
            .Where(d => d.Package is { } p && p.Reading.Contains("artifacts") && d.Viewers.Any(v => v.Extensions.Contains(ext)) && CanvasKinds.Enabled(d, choices))
            .OrderByDescending(d => d.Package!.ShipsWithCoWork).ThenBy(d => d.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return kind is null ? null : new Viewer(kind.Id, kind.Label, CanvasFrames.Address(kind, signer, opts));
    }
}
