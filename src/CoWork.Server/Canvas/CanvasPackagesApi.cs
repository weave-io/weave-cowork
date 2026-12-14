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
        // a canvas service trades its one-time code for a token that only opens the canvas hub, for its own package
        app.MapPost(CoWork.Contracts.CanvasProtocol.EnrolRoute, async (CoWork.Contracts.CanvasServiceEnrolRequest r, IEventStore store, CanvasServices services, Realtime rt) =>
        {
            if (!services.Enabled) return Err(400, "This server doesn't take canvas services (COWORK_CANVAS_SERVICES is off).");
            var token = Tokens.NewToken();
            var codeHash = Tokens.Hash((r.Code ?? "").Trim().ToUpperInvariant());
            string? error = null, packageId = null;
            store.Append(d =>
            {
                error = null;
                var row = d.Query<(string Id, long? Exp)>(@"SELECT s.package_id, cs.code_expires FROM canvas_service_secrets s JOIN canvas_services cs ON cs.package_id=s.package_id
                    JOIN canvas_packages p ON p.id=s.package_id WHERE s.code_hash=@codeHash AND p.status='installed'", new { codeHash }).FirstOrDefault();
                if (row.Id is null) { error = "That code isn't valid. It may have been used already."; return []; }
                if ((row.Exp ?? 0) < Db.Now()) { error = "That code has expired. Ask an admin for a new one."; return []; }
                packageId = row.Id;
                d.Execute("UPDATE canvas_service_secrets SET token_hash=@t, code_hash=NULL WHERE package_id=@packageId", new { t = Tokens.Hash(token), packageId });
                var host = (r.Host ?? "").Trim();
                return [new NewEvent(CanvasServices.Stream(packageId), "CanvasServiceEnrolled", new { packageId, host = host.Length == 0 ? null : host[..Math.Min(host.Length, 120)] })];
            });
            if (error is not null) return Err(400, error);
            await rt.ToAll(Changed);
            return Results.Ok(new CoWork.Contracts.CanvasServiceEnrolResponse(packageId!, CanvasServices.NameOf(packageId!), token));
        });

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
                var (p, code) = await commands.Install(files, AppHub.MemberId(ctx.User), ctx.RequestAborted);
                await rt.ToAll(Changed);
                return Results.Ok(new { id = p.Ref.Id, version = p.Ref.Version, title = p.Kind.Label, service = code is null ? null : ServiceCode(ctx, p.Ref.Id, code) });
            });
        }).DisableAntiforgery();
        // a new one-time code for a service package's service
        api.MapPost("/canvas-packages/{id}/code", async (string id, HttpContext ctx, Db db, CanvasPackageCommands commands, Realtime rt) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try
            {
                var code = commands.NewCode(id, AppHub.MemberId(ctx.User));
                await rt.ToAll(Changed);
                return Results.Ok(ServiceCode(ctx, id, code));
            }
            catch (CanvasPackageRefusedException e) { return Err(e.Status, e.Message); }
        });
        api.MapDelete("/canvas-packages/{id}", async (string id, HttpContext ctx, Db db, CanvasPackageCommands commands, CanvasServices services, Realtime rt) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try { commands.Remove(id, AppHub.MemberId(ctx.User)); }
            catch (CanvasPackageRefusedException e) { return Err(e.Status, e.Message); }
            await services.Revoke(id);
            await rt.ToAll(Changed);
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>What an admin gives a service package's service to enrol: its name, the one-time code (shown once) and this server's address.</summary>
    static object ServiceCode(HttpContext ctx, string packageId, string code) => new
    {
        name = CanvasServices.NameOf(packageId), code, expiresInMinutes = CanvasServices.CodeMinutes, server = $"{ctx.Request.Scheme}://{ctx.Request.Host}",
    };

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
        icon = p.IconData, kinds = new[] { new { id = p.Kind.Id, drawn = p.Kind.Drawn } }, reads = p.Ref.Reading,
        actions = p.Kind.Actions.Select(a => new { name = a.Name, description = a.Description, asks = a.Asks }), service = p.Kind.Service,
        files = files.Count, size = files.Values.Sum(f => (long)f.Length),
        manifest = System.Text.Encoding.UTF8.GetString(files["canvas.json"]),
    };

    /// <summary>A service package's service, as people see it: whether it has connected, is online or offline (and since when), and from where.</summary>
    public static object Service(CanvasServiceRow? s, string name) => new
    {
        name, status = s?.Status ?? "waiting", since = s?.OfflineSince ?? s?.ConnectedAt, host = s?.Host, codeExpires = s?.CodeExpires,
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
            service = p.Kind.Service is { } name ? Service(CanvasServices.Find(c, p.Ref.Id), name) : null,
        };
    }
}
