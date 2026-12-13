using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// The Canvas packages view and each project's choices, inline (so the install and the next Open canvas read their own writes): from
/// CanvasPackageInstalled and CanvasPackageRemoved (canvas-package-{id}, Artifacts) the packages an admin installed and their files; from
/// CanvasPackageEnabled and CanvasPackageDisabled (project-{id}, Projects) which a lead turned on or off. The Canvas kinds view reads both
/// (<see cref="CanvasKinds"/>, <see cref="CanvasPackages"/>).
/// </summary>
public sealed class CanvasPackageProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CanvasPackageInstalled":
            {
                var id = e.Str("packageId")!;
                x.Execute(@"INSERT INTO canvas_packages(id, version, title, publisher, manifest, status, installed_by, installed_at, removed_by, removed_at, position)
                    VALUES (@id,@version,@title,@publisher,@manifest,'installed',@by,@at,NULL,NULL,@pos)
                    ON CONFLICT(id) DO UPDATE SET version=excluded.version, title=excluded.title, publisher=excluded.publisher, manifest=excluded.manifest,
                      status='installed', installed_by=excluded.installed_by, installed_at=excluded.installed_at, removed_by=NULL, removed_at=NULL, position=excluded.position",
                    new { id, version = e.Str("version"), title = e.Str("title"), publisher = e.Str("publisher"), manifest = e.Data.GetProperty("manifest").GetRawText(),
                        by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                x.Execute("DELETE FROM canvas_package_files WHERE package_id=@id", new { id });
                foreach (var f in e.Data.GetProperty("files").EnumerateArray())
                    x.Execute("INSERT INTO canvas_package_files(package_id, path, sha256, size) VALUES (@id,@path,@sha,@size)",
                        new { id, path = f.GetProperty("path").GetString(), sha = f.GetProperty("sha256").GetString(), size = f.GetProperty("size").GetInt64() });
                break;
            }
            case "CanvasPackageRemoved":
                x.Execute("UPDATE canvas_packages SET status='removed', removed_by=@by, removed_at=@at WHERE id=@id", new { id = e.Str("packageId"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "CanvasPackageEnabled":
            case "CanvasPackageDisabled":
                x.Execute(@"INSERT INTO project_canvas_packages(project_id, package_id, enabled, by_id, at) VALUES (@p,@pkg,@on,@by,@at)
                    ON CONFLICT(project_id, package_id) DO UPDATE SET enabled=excluded.enabled, by_id=excluded.by_id, at=excluded.at",
                    new { p = e.Long("projectId"), pkg = e.Str("packageId"), on = e.Type == "CanvasPackageEnabled" ? 1 : 0, by = e.ActorId, at = e.OccurredAt });
                break;
        }
    }
}
