using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// The canvas packages' routes (docs/architecture/model/contexts/artifacts.c4, canvasPackages): an admin lists the packages, checks what a
/// package's .zip declares before installing it, installs it and removes it. Each checks that the caller is an admin. Every browser hears
/// <c>canvas-kinds-changed</c> after a change, and reads the kinds again.
/// </summary>
public static class CanvasPackagesApi
{
    public const string Changed = "canvas-kinds-changed";

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/canvas-packages", (HttpContext ctx, Db db, CanvasPackages packages) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, AppHub.MemberId(ctx.User))) return Err(403, "Only admins can do that.");
            return Results.Ok(Db.Snapshot(c, () => packages.All.Where(p => !p.Ref.Removed).Select(p => Row(c, p)).ToList()));
        });
        api.MapPost("/canvas-packages/check", async (HttpContext ctx, Db db, CanvasPackageCommands commands) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            return await Refusable(ctx, files => Results.Ok(Declares(commands.Check(files), files)));
        }).DisableAntiforgery();
        api.MapPost("/canvas-packages", async (HttpContext ctx, Db db, CanvasPackageCommands commands, Realtime rt) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            return await Refusable(ctx, async files =>
            {
                var p = await commands.Install(files, AppHub.MemberId(ctx.User), ctx.RequestAborted);
                await rt.ToAll(Changed);
                return Results.Ok(new { id = p.Ref.Id, version = p.Ref.Version, title = p.Kind.Label });
            });
        }).DisableAntiforgery();
        api.MapDelete("/canvas-packages/{id}", async (string id, HttpContext ctx, Db db, CanvasPackageCommands commands, Realtime rt) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try { commands.Remove(id, AppHub.MemberId(ctx.User)); }
            catch (CanvasPackageRefusedException e) { return Err(e.Status, e.Message); }
            await rt.ToAll(Changed);
            return Results.Ok(new { ok = true });
        });
    }

    static bool IsAdmin(Db db, HttpContext ctx) { using var c = db.Open(); return Access.IsAdmin(c, AppHub.MemberId(ctx.User)); }

    static IResult Err(int status, string error, IReadOnlyList<string>? problems = null) => Results.Json(new { error, problems }, statusCode: status);

    /// <summary>Reads the .zip from the form's <c>file</c> and runs <paramref name="run"/> on its files; a refusal is the answer.</summary>
    static async Task<IResult> Refusable(HttpContext ctx, Func<IReadOnlyDictionary<string, byte[]>, Task<IResult>> run)
    {
        if (!ctx.Request.HasFormContentType) return Err(400, "Send the package's .zip as a form's file.");
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        if (form.Files.GetFile("file") is not { } file) return Err(400, "Send the package's .zip as a form's file.");
        if (file.Length > CanvasPackageCommands.MostZipBytes) return Err(400, $"A package's .zip is at most {CanvasPackageCommands.MostZipBytes / 1024 / 1024} MB.");
        try
        {
            await using var s = file.OpenReadStream();
            using var ms = new MemoryStream(); await s.CopyToAsync(ms, ctx.RequestAborted); ms.Position = 0;
            return await run(CanvasPackageCommands.Unzip(ms));
        }
        catch (CanvasPackageRefusedException e) { return Err(e.Status, e.Message, e.Problems); }
    }

    static Task<IResult> Refusable(HttpContext ctx, Func<IReadOnlyDictionary<string, byte[]>, IResult> run) => Refusable(ctx, files => Task.FromResult(run(files)));

    /// <summary>What a package declares, as the install sheet shows it before it's installed.</summary>
    static object Declares(CanvasPackage p, IReadOnlyDictionary<string, byte[]> files) => new
    {
        id = p.Ref.Id, version = p.Ref.Version, title = p.Kind.Label, publisher = p.Ref.Publisher, description = p.Kind.Description, summary = p.Kind.Summary,
        icon = p.IconData, kinds = new[] { new { id = p.Kind.Id, drawn = p.Kind.Drawn } }, reads = p.Ref.Reading, actions = p.Kind.Actions.Select(a => new { name = a.Name, asks = a.Asks }),
        files = files.Count, size = files.Values.Sum(f => (long)f.Length),
        manifest = System.Text.Encoding.UTF8.GetString(files["canvas.json"]),
    };

    /// <summary>One package in the admin's list: what it declares, who installed it, and how many projects have it on.</summary>
    static object Row(SqliteConnection c, CanvasPackage p)
    {
        var installed = c.QueryFirstOrDefault<(long? By, long At)>("SELECT installed_by, installed_at FROM canvas_packages WHERE id=@id", new { id = p.Ref.Id });
        var enabledIn = p.Ref.ShipsWithCoWork
            ? c.ExecuteScalar<int>("SELECT COUNT(*) FROM projects WHERE id NOT IN (SELECT project_id FROM project_canvas_packages WHERE package_id=@id AND enabled=0)", new { id = p.Ref.Id })
            : c.ExecuteScalar<int>("SELECT COUNT(*) FROM project_canvas_packages WHERE package_id=@id AND enabled=1 AND project_id IN (SELECT id FROM projects)", new { id = p.Ref.Id });
        return new
        {
            id = p.Ref.Id, version = p.Ref.Version, title = p.Kind.Label, publisher = p.Ref.Publisher, summary = p.Kind.Summary, icon = p.IconData,
            kinds = new[] { p.Kind.Id }, reads = p.Ref.Reading, shipsWithCoWork = p.Ref.ShipsWithCoWork, enabledIn,
            installedBy = installed.By is { } by ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@by", new { by }) : null,
            installedAt = p.Ref.ShipsWithCoWork ? (long?)null : installed.At,
        };
    }
}
