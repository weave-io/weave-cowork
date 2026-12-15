using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// The connection packages' routes (docs/architecture/model/contexts/connections.c4, connectionPackages.packagesApi): an admin lists the packages,
/// checks what a package's .zip declares before installing it, installs it and removes it. Each checks that the caller is an admin.
/// </summary>
public static class ConnectionPackagesApi
{
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/connection-packages").RequireAuthorization();
        api.MapGet("", (HttpContext ctx, Db db, ConnectionPackages packages) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, AppHub.MemberId(ctx.User))) return Err(403, "Only admins can do that.");
            return Results.Ok(Db.Snapshot(c, () => packages.Kinds.Select(k => Row(c, k.Package)).ToList()));
        });
        api.MapPost("/check", async (HttpContext ctx, Db db, ConnectionPackageCommands commands) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            return await Refusable(ctx, files => Results.Ok(Declares(commands.Check(files), files)));
        }).DisableAntiforgery();
        api.MapPost("", async (HttpContext ctx, Db db, ConnectionPackageCommands commands) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            return await Refusable(ctx, files =>
            {
                var p = commands.Install(files, AppHub.MemberId(ctx.User));
                return Results.Ok(new { id = p.Id, version = p.Version, title = p.Title });
            });
        }).DisableAntiforgery();
        api.MapDelete("/{id}", (string id, HttpContext ctx, Db db, ConnectionPackageCommands commands) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try { commands.Remove(id, AppHub.MemberId(ctx.User)); }
            catch (ConnectionPackageRefusedException e) { return Err(e.Status, e.Message); }
            return Results.Ok(new { ok = true });
        });
    }

    static bool IsAdmin(Db db, HttpContext ctx) { using var c = db.Open(); return Access.IsAdmin(c, AppHub.MemberId(ctx.User)); }

    static IResult Err(int status, string error, IReadOnlyList<string>? problems = null) => Results.Json(new { error, problems }, statusCode: status);

    /// <summary>Reads the .zip from the form's <c>file</c> and runs <paramref name="run"/> on its files; a refusal is the answer.</summary>
    static async Task<IResult> Refusable(HttpContext ctx, Func<IReadOnlyDictionary<string, byte[]>, IResult> run)
    {
        if (!ctx.Request.HasFormContentType) return Err(400, "Send the package's .zip as a form's file.");
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        if (form.Files.GetFile("file") is not { } file) return Err(400, "Send the package's .zip as a form's file.");
        if (file.Length > ConnectionPackageCommands.MostZipBytes) return Err(400, $"A connection package's .zip is at most {ConnectionPackageCommands.MostZipBytes / 1024 / 1024} MB.");
        try
        {
            await using var s = file.OpenReadStream();
            using var ms = new MemoryStream(); await s.CopyToAsync(ms, ctx.RequestAborted); ms.Position = 0;
            return run(ConnectionPackageCommands.Unzip(ms));
        }
        catch (ConnectionPackageRefusedException e) { return Err(e.Status, e.Message, e.Problems); }
    }

    static string Host(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Authority : url;

    /// <summary>What a package declares, in the terms the install sheet shows: what it reaches, how it connects, what a resource is, how a call
    /// names one, what writes, and where who asked goes.</summary>
    static object What(ConnectionPackage p) => new
    {
        id = p.Id, version = p.Version, title = p.Title, publisher = p.Publisher, summary = p.Summary, icon = p.IconData, shipsWithCoWork = p.ShipsWithCoWork,
        reaches = p.Mcp.Select(m => Host(m.Url)).ToList(),
        connects = new { authorize = Host(p.OAuth.Authorize), scopes = p.OAuth.Scopes, extras = p.OAuth.Extras.Select(e => $"{e.Key}={e.Value}").ToList() },
        resource = new
        {
            one = p.Resource.One, many = p.Resource.Many, listedBy = p.Resource.List.Tool, matchedBy = p.Resource.MatchedBy,
            namedBy = p.Resource.Named.SelectMany(r => r.Arguments).Distinct().ToList(),
            patterns = p.Resource.Named.Any(r => r.Pattern is not null),
        },
        account = p.Account.Tool,
        unknownWrites = p.UnknownWrites,
        whoAsked = p.WhoAsked.Select(w => new { tool = w.Key, into = w.Value.Into }).ToList(),
        words = p.Words.Count,
    };

    static object Declares(ConnectionPackage p, IReadOnlyDictionary<string, byte[]> files) => new
    {
        package = What(p), files = files.Count, size = files.Values.Sum(f => (long)f.Length),
        manifest = System.Text.Encoding.UTF8.GetString(files["connection.json"]),
    };

    /// <summary>One package in the admin's list: what it declares, who installed it, and how many of the company's connections use it.</summary>
    static object Row(SqliteConnection c, ConnectionPackage p)
    {
        var installed = c.QueryFirstOrDefault<(long? By, long At)>("SELECT installed_by, installed_at FROM connection_packages WHERE id=@id AND status='installed'", new { id = p.Id });
        return new
        {
            package = What(p),
            installedBy = installed.By is { } by ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@by", new { by }) : null,
            installedAt = p.ShipsWithCoWork ? (long?)null : installed.At,
            connections = c.ExecuteScalar<int>("SELECT COUNT(*) FROM connections WHERE kind=@id AND removed_at IS NULL", new { id = p.Id }),
        };
    }
}
