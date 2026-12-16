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
        // a connection service trades its one-time code for a token that only opens the connection hub, for its own package
        app.MapPost(CoWork.Contracts.ConnectionProtocol.EnrolRoute, (CoWork.Contracts.ConnectionServiceEnrolRequest r, IEventStore store) =>
        {
            var token = Tokens.NewToken();
            var codeHash = Tokens.Hash((r.Code ?? "").Trim().ToUpperInvariant());
            string? error = null, packageId = null;
            store.Append(d =>
            {
                error = null;
                var row = d.Query<(string Id, long? Exp)>(@"SELECT s.package_id, cs.code_expires FROM connection_service_secrets s JOIN connection_services cs ON cs.package_id=s.package_id
                    JOIN connection_packages p ON p.id=s.package_id WHERE s.code_hash=@codeHash AND p.status='installed'", new { codeHash }).FirstOrDefault();
                if (row.Id is null) { error = "That code isn't valid. It may have been used already."; return []; }
                if ((row.Exp ?? 0) < Db.Now()) { error = "That code has expired. Ask an admin for a new one."; return []; }
                packageId = row.Id;
                d.Execute("UPDATE connection_service_secrets SET token_hash=@t, code_hash=NULL WHERE package_id=@packageId", new { t = Tokens.Hash(token), packageId });
                var host = (r.Host ?? "").Trim();
                return [new NewEvent(ConnectionServices.Stream(packageId), "ConnectionServiceEnrolled", new { packageId, host = host.Length == 0 ? null : host[..Math.Min(host.Length, 120)] })];
            });
            if (error is not null) return Err(400, error);
            return Results.Ok(new CoWork.Contracts.ConnectionServiceEnrolResponse(packageId!, $"{packageId}-service", token));
        });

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
                var (p, code) = commands.Install(files, AppHub.MemberId(ctx.User));
                return Results.Ok(new { id = p.Id, version = p.Version, title = p.Title, service = code is null ? null : ServiceCode(ctx, p.ServiceName, code) });
            });
        }).DisableAntiforgery();
        // a new one-time code for a service package's service
        api.MapPost("/{id}/code", (string id, HttpContext ctx, Db db, ConnectionPackageCommands commands) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try { return Results.Ok(ServiceCode(ctx, $"{id}-service", commands.NewCode(id, AppHub.MemberId(ctx.User)))); }
            catch (ConnectionPackageRefusedException e) { return Err(e.Status, e.Message); }
        });
        api.MapDelete("/{id}", async (string id, HttpContext ctx, Db db, ConnectionPackageCommands commands, ConnectionServices services) =>
        {
            if (!IsAdmin(db, ctx)) return Err(403, "Only admins can do that.");
            try { commands.Remove(id, AppHub.MemberId(ctx.User)); }
            catch (ConnectionPackageRefusedException e) { return Err(e.Status, e.Message); }
            await services.Revoke(id);
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>What an admin gives a service package's service to enrol: its name, the one-time code (shown once) and this server's address.</summary>
    static object ServiceCode(HttpContext ctx, string name, string code) => new
    {
        name, code, expiresInMinutes = ConnectionServices.CodeMinutes, server = $"{ctx.Request.Scheme}://{ctx.Request.Host}",
    };

    /// <summary>A service package's service, as people see it: whether it has connected, is online or offline (and since when), and from where.</summary>
    static object? Service(SqliteConnection c, ConnectionPackage p) => !p.Service ? null : ConnectionServices.Find(c, p.Id) is { } s
        ? new { name = s.Name, status = s.Status, since = s.OfflineSince ?? s.ConnectedAt, host = s.Host, codeExpires = s.CodeExpires }
        : new { name = p.ServiceName, status = "waiting", since = (long?)null, host = (string?)null, codeExpires = (long?)null };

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
        service = p.Service ? p.ServiceName : null,
        reaches = p.Mcp.Select(m => Host(m.Url)).ToList(),
        connects = p.OAuth is { } o ? new { authorize = Host(o.Authorize), scopes = o.Scopes, extras = o.Extras.Select(e => $"{e.Key}={e.Value}").ToList() } : null,
        resource = new
        {
            one = p.Resource.One, many = p.Resource.Many, listedBy = p.Resource.List?.Tool, matchedBy = p.Resource.MatchedBy,
            namedBy = p.Resource.Named.SelectMany(r => r.Arguments).Distinct().ToList(),
            patterns = p.Resource.Named.Any(r => r.Pattern is not null), accountWide = p.Resource.AccountWide,
            lookups = p.Resource.Named.Where(r => r.Lookup is not null).Select(r => new { arguments = r.Arguments, tool = r.Lookup!.Tool, read = r.Lookup.Read.TrimStart('/') }),
        },
        account = p.Account is { FromIdToken: true } ? null : p.Account?.Tool,
        accountFromSignIn = p.Account?.FromIdToken ?? false,
        unknownWrites = p.UnknownWrites,
        tools = (p.Tools ?? []).Select(x => new { name = x.Name, description = x.Description, writes = x.Writes, asks = x.Asks, resource = x.Resource, placedByService = x.PlacedByService }),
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
            service = Service(c, p),
        };
    }
}
