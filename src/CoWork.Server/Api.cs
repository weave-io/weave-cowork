using System.Security.Claims;
using System.Text.Json;
using System.Text.RegularExpressions;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace CoWork.Server;

public record InviteBody(int? MaxUses, int? ExpiresInDays);
public record ChannelBody(string? Name, string? Topic, bool? IsPrivate, string? Kind = null, long? ProjectId = null, string[]? Tags = null, long? AnsweredBy = null);
/// <param name="ClientId">The id the browser gave the message before sending it: sent again with the same one, it is the same post.</param>
public record PostBody(string Body, long? ThreadId, QuoteBody? Quote = null, string? ClientId = null, string[]? FileIds = null, string? Title = null, string[]? Tags = null);
/// <summary>A reply written under the canvas quotes what the person was looking at, and its version: an artifact, or another canvas.</summary>
/// <summary>What a reply written under the canvas quotes: an artifact's version, or a canvas at a version (0: as it is now), and, for a
/// whiteboard, the ids of the parts selected (whiteboard slice 2, decision 12).</summary>
/// <summary>What a reply quotes: an artifact's version, or a canvas's; for a whiteboard the parts selected on it, and for Turn into a Diagram or a
/// Plan what to make of them ("diagram" or "plan").</summary>
public record QuoteBody(long? ArtifactId, int Version, long? CanvasId = null, string[]? Parts = null, string? TurnInto = null);
public record AnswerBody(string? OptionId);
/// <summary>An edit: the new words, and whether the agents this message was given to get them (on unless false).</summary>
/// <summary>Who to talk to in a direct or group message (besides the caller).</summary>
public record DirectBody(long[]? MemberIds, long? ProjectId = null);
/// <summary>A status: an emoji, a few words, and when it clears (null: when they clear it).</summary>
public record StatusBody(string? Emoji, string? Text, long? Until);
public record EditBody(string? Body, bool? TellAgents);
public record RoleBody(string Role);
public record AgentEditBody(string? DisplayName, string? About, string? Instructions, string? HarnessCommand, string? AgentFolder, bool? RecordToolOutput = null, string? Image = null, string? Model = null, long? ModelProviderId = null, string? HarnessProfile = null)
{
    /// <summary>The agent folder's name before 3 December 2026; only read to say it's <c>agentFolder</c> now.</summary>
    public JsonElement? Workspace { get; init; }
}
/// <param name="Placement">runner: a personal agent: its owner connects a runner; pool: a team agent, a sandbox per thread on a pool.</param>
public record AgentBody(string Handle, string? DisplayName, string? About, string? Instructions, string? HarnessCommand, string? AgentFolder, string? Placement = null, string? Image = null, string? Model = null, long? ModelProviderId = null, string? HarnessProfile = null, string? BuiltIn = null)
{
    /// <summary>The agent folder's name before 3 December 2026; only read to say it's <c>agentFolder</c> now.</summary>
    public JsonElement? Workspace { get; init; }
}

public static partial class Api
{
    static readonly Regex HandleRx = new(@"^[a-z0-9][a-z0-9_-]{1,30}$");
    static readonly Regex ChannelRx = new(@"^[a-z0-9][a-z0-9_-]{0,39}$");

    static long Me(HttpContext c) => long.Parse(c.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    /// <summary>A post, an edit or a reopen in an archived thread: nobody posts in it, and it never changes again (thread archive).</summary>
    static IResult Archived() => Results.Json(new { error = "This thread is archived. Its history stays, but nobody posts in it.", archived = true }, statusCode: 409);
    /// <summary>A version as the web app reads it: the commit, its short form, and the commit's date in unix milliseconds (null when the build
    /// didn't know them).</summary>
    internal static object VersionDto(BuildVersion v) => new { commit = v.Commit, shortCommit = v.ShortCommit, date = v.Date?.ToUnixTimeMilliseconds() };

    /// <summary>A request field that was renamed: a client still sending the old name is told the new one, rather than the field being
    /// dropped as unknown and the request going through without it. Null when the old name wasn't sent.</summary>
    static IResult? Renamed(JsonElement? sent, string was, string now) =>
        sent is null or { ValueKind: JsonValueKind.Null or JsonValueKind.Undefined } ? null : Err(400, $"`{was}` is now `{now}`.");

    internal static async Task SignIn(HttpContext ctx, long memberId)
    {
        var id = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, memberId.ToString()) }, CookieAuthenticationDefaults.AuthenticationScheme);
        await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(id), new AuthenticationProperties { IsPersistent = true });
    }


    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api");
        var authed = api.MapGroup("").RequireAuthorization();

        MapAuth(app, api);

        // ---- invite links (public part) ----
        api.MapGet("/invites/{code}", (string code, Db db) =>
        {
            using var c = db.Open();
            var (inv, reason) = CheckInvite(c, code);
            var name = c.ExecuteScalar<string>("SELECT value FROM settings WHERE key='server_name'");
            var by = inv is null ? null : c.ExecuteScalar<string>("SELECT display_name FROM members WHERE id=@id", new { id = inv.CreatedBy });
            return Results.Ok(new { valid = reason is null, reason, serverName = name, invitedBy = by });
        });

        // ---- everything below needs a signed-in person ----
        authed.MapGet("/bootstrap", (HttpContext ctx, Db db, RunnerRegistry runners, PoolRegistry pools, VoicePresence voice, VoiceOptions vo, IEventStore store, BuildVersion version) =>
        {
            var me = Me(ctx);
            var position = store.Head();          // read first: a browser catches up from here, so nothing after it can be missed
            using var c = db.Open();
            var server = c.ExecuteScalar<string>("SELECT value FROM settings WHERE key='server_name'");
            var poolOnline = pools.Online.Count > 0;         // a team agent is available while a pool is online
            var members = c.Query<MemberRow>(Q.MemberSelect).Select(m => Q.MemberDto(m, m.Kind == "agent" && (m.IsTeamAgent ? poolOnline : runners.IsOnline(m.Id)))).ToList();
            var visible = Access.VisibleChannelIds(c, me).ToHashSet();
            var channels = c.Query<ChannelRow>("SELECT * FROM channels ORDER BY name").Where(ch => visible.Contains(ch.Id)).Select(ch => new
            {
                id = ch.Id, name = ch.Name, kind = ch.Kind, topic = ch.Topic, isPrivate = ch.IsPrivate, creatorId = ch.CreatorId,
                memberIds = c.Query<long>("SELECT member_id FROM channel_audience WHERE channel_id=@id ORDER BY member_id", new { id = ch.Id }).ToList(),
                projectId = ch.ProjectId,
                canManage = Access.CanManage(c, ch, me),
                tags = ch.Kind == "forum" ? ch.Tags : null, answeredBy = ch.AnsweredBy,      // a forum (slice 11)
            }).ToList();
            var isAdmin = Access.IsAdmin(c, me);
            var projects = c.Query<ProjectRow>("SELECT * FROM projects ORDER BY name").Where(p => Access.CanSeeProject(c, p.Id, me))
                .Select(p => new { id = p.Id, name = p.Name, about = p.About, role = Access.ProjectRole(c, p.Id, me), canEdit = Access.CanEditProject(c, p.Id, me) }).ToList();
            var presence = voice.Snapshot().Where(kv => visible.Contains(kv.Key)).ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);
            var services = ServicesApi.Bootstrap(c, visible);          // not members: the authors of services' posts, and where each may post
            var automations = AutomationsApi.Bootstrap(c, me);          // not members either: the authors of what automations post, and what each watches
            var libraries = LibraryApi.Bootstrap(c, me);                 // the projects whose library is on: Library in the sidebar
            var libraryAuthors = LibraryApi.Authors(c, me);              // not members: the authors of filing rounds' openings
            return Results.Ok(new { position, server = new { name = server, version = VersionDto(version) }, meId = me, isAdmin, members, channels, projects, services, automations, libraries, libraryAuthors,
                voice = new { enabled = vo.Enabled, url = vo.Url }, voicePresence = presence,
                customEmoji = CustomEmoji.Names(c),       // the server's own emoji (slice 12), each at /api/emoji/{name}
                pools = Sandboxes.PoolNotice(c, isAdmin),          // admins: pools offline, none online, threads waiting (null for everyone else)
                updates = HostingApi.Trouble(c, isAdmin, version) });   // admins: updates failing since, still on, tries (null otherwise)
        });

        // ---- which version this server is (Hosting): for everyone signed in, never before sign-in ----
        authed.MapGet("/version", (BuildVersion version) => Results.Ok(VersionDto(version)));

        // ---- invite links (admin) ----
        authed.MapGet("/invites", (HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            var rows = c.Query(@"SELECT ic.code, i.created_by, i.created_at, i.expires_at, i.max_uses, i.uses, m.display_name AS by_name
                    FROM invites i JOIN invite_codes ic ON ic.invite_id=i.id JOIN members m ON m.id=i.created_by
                    WHERE i.revoked=0 AND i.expires_at>@now ORDER BY i.created_at DESC, i.id DESC", new { now = Db.Now() })
                .Select(r => new { code = (string)r.code, createdBy = (long)r.created_by, byName = (string)r.by_name, createdAt = (long)r.created_at, expiresAt = (long)r.expires_at, maxUses = (long)r.max_uses, uses = (long)r.uses });
            return Results.Ok(rows);
        });
        authed.MapPost("/invites", (InviteBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            using (var c = db.Open()) if (!Access.IsAdmin(c, Me(ctx))) return Err(403, "Only admins can do that.");
            var me = Me(ctx);
            var code = Tokens.NewInviteCode();
            var days = Math.Clamp(b.ExpiresInDays ?? 7, 1, 90); var uses = Math.Clamp(b.MaxUses ?? 10, 1, 1000);
            store.Append(d =>
            {
                var id = d.NextId("invites");
                d.Execute("INSERT OR REPLACE INTO invite_codes(invite_id, code) VALUES (@id,@code)", new { id, code });       // the code is a secret: it stays out of the event
                return new[] { new NewEvent("server", "InviteCreated", new { inviteId = id, createdBy = me, expiresAt = DateTimeOffset.UtcNow.AddDays(days).ToUnixTimeMilliseconds(), maxUses = uses }, me) };
            });
            return Results.Ok(new { code });
        });
        authed.MapDelete("/invites/{code}", (string code, HttpContext ctx, Db db, IEventStore store) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.IsAdmin(c, me)) return Err(403, "Only admins can do that.");
            if (c.ExecuteScalar<long?>("SELECT invite_id FROM invite_codes WHERE code=@code", new { code }) is { } inviteId)
                store.Append(new[] { new NewEvent("server", "InviteRevoked", new { inviteId }, me) });
            return Results.Ok(new { ok = true });
        });

        MapChannels(authed);
        MapPosts(authed);
        MapReactions(authed);
        MapLater(authed);
        MapDirect(authed);
        MapSideConversations(authed);
        MapScheduled(authed);
        Files.Map(app, authed);
        Forums.Map(authed);
        CustomEmoji.Map(authed);
        // a person's status (slice 12): only their own, in their own stream; everyone sees it while it lasts
        authed.MapPut("/me/status", async (StatusBody b, HttpContext ctx, Realtime rt, IEventStore store) =>
        {
            var me = Me(ctx);
            var text = (b.Text ?? "").Trim();
            if (text.Length == 0) return Err(400, "Say what your status is.");
            if (text.Length > 80) return Err(400, "That's too long (80 characters at most).");
            var emoji = string.IsNullOrWhiteSpace(b.Emoji) ? null : b.Emoji.Trim();
            if (emoji is not null && !Reactions.IsEmoji(emoji)) return Err(400, "A status has one emoji.");
            if (b.Until is { } until && until <= Db.Now()) return Err(400, "Pick a time that hasn't passed.");
            store.Append([new NewEvent($"person-{me}", "StatusSet", new { emoji, text, until = b.Until }, me)]);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });
        authed.MapDelete("/me/status", async (HttpContext ctx, Realtime rt, IEventStore store) =>
        {
            var me = Me(ctx);
            store.Append([new NewEvent($"person-{me}", "StatusCleared", new { }, me)]);
            await rt.ToAll("bootstrap-changed");
            return Results.Ok(new { ok = true });
        });
        MapThreads(authed);
        MapPeople(authed);
        MapAgents(api, authed);
        MapPools(api, authed);
        MapModelProviders(authed);
        MapLocked(authed);
        MapViews(authed);
        MapProjects(authed);
    }

    const string InviteSql = "SELECT i.id, ic.code, i.created_by, i.expires_at, i.max_uses, i.uses, i.revoked FROM invite_codes ic JOIN invites i ON i.id=ic.invite_id WHERE ic.code=@code";

    static (InviteRow? inv, string? reason) CheckInvite(Microsoft.Data.Sqlite.SqliteConnection c, string code) => CheckInvite(c.QueryFirstOrDefault<InviteRow>(InviteSql, new { code }));

    static (InviteRow? inv, string? reason) CheckInvite(InviteRow? inv)
    {
        if (inv is null) return (null, "That invite link doesn't exist.");
        if (inv.Revoked) return (inv, "That invite link was revoked.");
        if (inv.ExpiresAt < Db.Now()) return (inv, "That invite link has expired.");
        if (inv.Uses >= inv.MaxUses) return (inv, "That invite link has been used up.");
        return (inv, null);
    }
}

public class InviteRow
{
    public long Id { get; set; }
    public string Code { get; set; } = "";
    public long CreatedBy { get; set; }
    public long ExpiresAt { get; set; }
    public long MaxUses { get; set; }
    public long Uses { get; set; }
    public bool Revoked { get; set; }
}
