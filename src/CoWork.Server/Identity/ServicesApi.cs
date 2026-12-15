using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Services' routes (Identity). A job posts to <see cref="PostRoute"/> with its own OIDC token as a bearer token, never with a sign-in. Admins
/// manage services under Server settings › Services; everyone signed in reads, in the bootstrap, which services there are (to show their posts)
/// and which of the channels they can see each may post in.
/// </summary>
public static class ServicesApi
{
    /// <summary>Post as a service (the contract a CI job uses).</summary>
    public const string PostRoute = "/api/services/posts";

    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static long Me(HttpContext ctx) => long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static void Map(WebApplication app)
    {
        app.MapPost(PostRoute, async (HttpContext ctx, Services services, ServicePostBody? body) =>
        {
            var done = await services.Post(ctx.Request.Headers.Authorization.ToString(), body, ctx.RequestAborted);
            if (done.Refused is not null)
            {
                if (done.Status == 401) ctx.Response.Headers.WWWAuthenticate = "Bearer";
                return Err(done.Status, done.Refused);
            }
            return Results.Ok(new { postId = done.Id });
        });

        var admin = app.MapGroup("/api/services").RequireAuthorization();
        admin.MapGet("", (HttpContext ctx, Db db, ServicePresets presets) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            // everyone else reads it, not changes it: the services that may post in channels they can see, and only those channels. No Recent
            // sign-ins (a refusal names repositories and refs), no presets.
            if (!Access.IsAdmin(c, me))
            {
                var visible = Access.VisibleChannelIds(c, me).ToHashSet();
                return Results.Ok(new
                {
                    canManage = false,
                    admins = c.Query<string>("SELECT m.display_name FROM people p JOIN members m ON m.id=p.member_id WHERE p.role='admin' AND m.removed=0 ORDER BY m.display_name").ToList(),
                    presets = Array.Empty<object>(),
                    services = Services.All(c).Where(s => !s.Removed && Services.ChannelsOf(c, s.Id).Any(visible.Contains))
                        .Select(s => View(c, s, presets, visible)).ToList(),
                });
            }
            return Results.Ok(new
            {
                canManage = true,
                audience = $"{ctx.Request.Scheme}://{ctx.Request.Host}",           // this server's own address, as the admin's browser reaches it
                presets = presets.All.Select(p => new
                {
                    id = p.Id, name = p.Name, issuer = p.Issuer, issuerPlaceholder = p.IssuerPlaceholder, issuerFixed = p.IssuerFixed, job = p.Job,
                    fields = ServicePresets.Fields.Where(p.Fields.ContainsKey).Select(f => new { key = f, claim = p.Fields[f].Claim, example = p.Fields[f].Example }),
                }),
                services = Services.All(c).Where(s => !s.Removed).Select(s => View(c, s, presets)).ToList(),
            });
        });
        admin.MapPost("", (ServiceBody b, HttpContext ctx, Db db, Services services, Realtime rt) => Command(ctx, db, rt, me => services.Add(b, me)));
        admin.MapPut("/{id:long}", (long id, ServiceBody b, HttpContext ctx, Db db, Services services, Realtime rt) => Command(ctx, db, rt, me => services.Change(id, b, me)));
        admin.MapDelete("/{id:long}", (long id, HttpContext ctx, Db db, Services services, Realtime rt) => Command(ctx, db, rt, me => services.Remove(id, me)));
    }

    static async Task<IResult> Command(HttpContext ctx, Db db, Realtime rt, Func<long, Services.Outcome> command)
    {
        var me = Me(ctx);
        using (var c = db.Open()) if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
        var done = command(me);
        if (done.Refused is not null) return Err(done.Status, done.Refused);
        await rt.ToAll("bootstrap-changed");             // its posts' author, and the channels' member lists, change for everyone
        return Results.Ok(new { id = done.Id });
    }

    /// <summary>A service as Server settings › Services shows it: what it trusts, where it may post, and its recent sign-ins.</summary>
    static object View(SqliteConnection c, ServiceRow s, ServicePresets presets, ISet<long>? visible = null)
    {
        var preset = presets.Find(s.Preset);
        var channelIds = Services.ChannelsOf(c, s.Id).Where(id => visible is null || visible.Contains(id)).ToList();
        return new
        {
            id = s.Id, name = s.Name, preset = s.Preset, presetName = preset?.Name ?? s.Preset, issuer = s.Issuer, audience = s.Audience,
            claims = s.ClaimValues, channelIds,
            channels = channelIds.Select(id => Q.Channel(c, id)?.Name).Where(n => n is not null),
            addedBy = s.AddedBy is { } by ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@by", new { by }) : null, addedAt = s.AddedAt,
            job = visible is null ? null : preset?.Job,          // what goes in the job, for whoever writes it
            recent = visible is not null ? null : c.Query<SignIn>(@"SELECT si.at, si.ok, ch.name AS channel, si.reason, si.detail FROM service_sign_ins si LEFT JOIN channels ch ON ch.id=si.channel_id
                                      WHERE si.service_id=@id ORDER BY si.position DESC LIMIT 10", new { id = s.Id })
                .Select(r => new { at = r.At, ok = r.Ok, channel = r.Channel, reason = r.Reason, said = r.Detail is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(r.Detail) }),
        };
    }

    sealed class SignIn { public long At { get; set; } public bool Ok { get; set; } public string? Channel { get; set; } public string? Reason { get; set; } public string? Detail { get; set; } }

    /// <summary>The bootstrap's services: every one there is or was (its old posts still need its name), with the channels the caller can see that
    /// it may post in. Never what it trusts.</summary>
    public static object Bootstrap(SqliteConnection c, ISet<long> visible) =>
        Services.All(c).Select(s => new { id = s.Id, name = s.Name, removed = s.Removed, channelIds = Services.ChannelsOf(c, s.Id).Where(visible.Contains).ToList() }).ToList();
}
