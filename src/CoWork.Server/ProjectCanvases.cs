using Dapper;

namespace CoWork.Server;

public record CanvasPackageChoiceBody(bool Enabled);

/// <summary>
/// Enable canvas package (docs/architecture/model/contexts/projects.c4, projectList.enablePackage): a lead (or an admin) turns an installed
/// canvas package on or off for a project, recorded as CanvasPackageEnabled or CanvasPackageDisabled in <c>project-{id}</c>. A package that
/// ships with CoWork is on until a lead turns it off; one an admin installed is off until a lead turns it on. Turning it to what it already is
/// records nothing. Which packages there are, it reads from Artifacts' Canvas kinds view (<see cref="CanvasPackages"/>).
/// Also the project settings' Canvases section: the kinds CoWork draws itself, and each package's kind with whether it's on here.
/// </summary>
public static class ProjectCanvases
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/projects/{id:long}/canvases", (long id, HttpContext ctx, Db db, CanvasRegistry registry, CanvasPackages packages) =>
        {
            using var c = db.Open();
            var me = AppHub.MemberId(ctx.User);
            if (!Access.CanSeeProject(c, id, me)) return Results.Json(new { error = "No such project." }, statusCode: 404);
            var choices = CanvasKinds.Choices(c, id);
            return Results.Ok(new
            {
                canChange = Access.CanEditProject(c, id, me),
                builtIn = registry.All.Select(k => k.Declaration).Where(d => d.Drawn == CanvasKindDeclaration.BuiltIn)
                    .Select(d => new { id = d.Id, label = d.Label, summary = d.Summary ?? d.Description, viewers = d.Viewers.Select(v => v.Id) }),
                packages = packages.All.Where(p => !p.Ref.Removed).OrderBy(p => p.Ref.ShipsWithCoWork ? 0 : 1).ThenBy(p => p.Kind.Label, StringComparer.Ordinal).Select(p => new
                {
                    id = p.Ref.Id, kind = p.Kind.Id, label = p.Kind.Label, summary = p.Kind.Summary, version = p.Ref.Version, publisher = p.Ref.Publisher, icon = p.IconData,
                    shipsWithCoWork = p.Ref.ShipsWithCoWork, reads = p.Ref.Reading, enabled = CanvasKinds.Enabled(p.Kind, choices),
                }),
            });
        });
        api.MapPut("/projects/{id:long}/canvas-packages/{packageId}", async (long id, string packageId, CanvasPackageChoiceBody b, HttpContext ctx, Db db,
            IEventStore store, CanvasPackages packages, Realtime rt) =>
        {
            var me = AppHub.MemberId(ctx.User);
            using (var c = db.Open())
            {
                if (!Access.CanSeeProject(c, id, me)) return Results.Json(new { error = "No such project." }, statusCode: 404);
                if (!Access.CanEditProject(c, id, me)) return Results.Json(new { error = "Only the project's leads or an admin can turn canvases on or off." }, statusCode: 403);
            }
            if (packages.Find(packageId) is not { Ref.Removed: false } package) return Results.Json(new { error = "There's no canvas package with that id installed." }, statusCode: 404);
            var changed = Choose(store, id, package, b.Enabled, me);
            if (changed) await rt.ToAll(CanvasPackagesApi.Changed);
            return Results.Ok(new { enabled = b.Enabled });
        });
    }

    /// <summary>The command: records CanvasPackageEnabled or CanvasPackageDisabled unless the package is already so in the project.</summary>
    public static bool Choose(IEventStore store, long projectId, CanvasPackage package, bool enabled, long by) =>
        store.Append(ctx =>
        {
            var now = CanvasKinds.Enabled(package.Kind, CanvasKinds.Choices(ctx, projectId));
            if (now == enabled) return [];
            return [new NewEvent($"project-{projectId}", enabled ? "CanvasPackageEnabled" : "CanvasPackageDisabled", new { projectId, packageId = package.Ref.Id }, by)];
        }).Count > 0;
}
