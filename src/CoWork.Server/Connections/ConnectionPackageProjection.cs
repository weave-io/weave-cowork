namespace CoWork.Server;

/// <summary>
/// The Connection packages view, inline (so an install and the next Connect a service read their own writes): from ConnectionPackageInstalled
/// and ConnectionPackageRemoved (connection-package-{id}, Connections) the packages an admin installed, with their connection.json and icon.
/// <see cref="ConnectionPackages"/> reads it into the package kinds.
/// </summary>
public sealed class ConnectionPackageProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ConnectionPackageInstalled":
                x.Execute(@"INSERT INTO connection_packages(id, version, title, publisher, manifest, icon, status, installed_by, installed_at, removed_by, removed_at, position)
                    VALUES (@id,@version,@title,@publisher,@manifest,@icon,'installed',@by,@at,NULL,NULL,@pos)
                    ON CONFLICT(id) DO UPDATE SET version=excluded.version, title=excluded.title, publisher=excluded.publisher, manifest=excluded.manifest, icon=excluded.icon,
                      status='installed', installed_by=excluded.installed_by, installed_at=excluded.installed_at, removed_by=NULL, removed_at=NULL, position=excluded.position",
                    new { id = e.Str("packageId"), version = e.Str("version"), title = e.Str("title"), publisher = e.Str("publisher"), manifest = e.Data.GetProperty("manifest").GetRawText(),
                        icon = e.Str("icon"), by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            case "ConnectionPackageRemoved":
                x.Execute("UPDATE connection_packages SET status='removed', removed_by=@by, removed_at=@at WHERE id=@id", new { id = e.Str("packageId"), by = e.ActorId, at = e.OccurredAt });
                break;
        }
    }
}
