using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>What an admin says a service is: its name, the preset it's made from, the issuer and audience its tokens carry, the claims to match
/// (repository, ref, workflow, environment, sub) and the channels it may post in.</summary>
public record ServiceBody(string? Name, string? Preset, string? Issuer, string? Audience, Dictionary<string, string?>? Claims, long[]? ChannelIds);

/// <summary>A post from a service: the channel's name and the text, and the client id the job gave it (the same client id from the same
/// service is the same post, so a retried job posts once). Who posts comes from the token, never from this.</summary>
public record ServicePostBody(string? Channel, string? Body, string? ClientId = null);

/// <summary>A service as stored (<c>services</c>).</summary>
public sealed class ServiceRow
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Preset { get; set; } = "";
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string Claims { get; set; } = "{}";
    public long? AddedBy { get; set; }
    public long AddedAt { get; set; }
    public bool Removed { get; set; }

    public Dictionary<string, string> ClaimValues => JsonSerializer.Deserialize<Dictionary<string, string>>(Claims) ?? new();
}

/// <summary>
/// Services (Identity): a caller that is neither a person nor an agent, such as checkout-app CI, known by an OIDC issuer and the claims to match.
/// Admins add, change and remove one (ServiceAdded, ServiceChanged, ServiceRemoved in <c>service-{id}</c>). A job posts with its own short-lived
/// token, and nothing is stored for it: Post as a service checks the token (<see cref="ServiceTokens"/>), finds the service whose audience and
/// claims it matches and, in a channel that service may post in, records an ordinary MessagePosted with the service as the author. Its mentions
/// start no agent (the dispatcher never sees it). A token that nearly matches a service (its issuer, and at least one of its claims) and is still
/// refused is recorded as ServiceRefused, with the reason, for the admin to read; the token itself never is.
/// </summary>
public sealed class Services(Db db, IEventStore store, ServicePresets presets, ServiceTokens tokens)
{
    public const int MaxBody = 8000;
    const string Select = "SELECT member_id AS Id, name, preset, issuer, audience, claims, added_by, added_at, removed FROM services";

    public static IReadOnlyList<ServiceRow> All(SqliteConnection c) => c.Query<ServiceRow>(Select + " ORDER BY removed, name COLLATE NOCASE, member_id").ToList();
    public static ServiceRow? Find(SqliteConnection c, long id) => c.QueryFirstOrDefault<ServiceRow>(Select + " WHERE member_id=@id", new { id });
    public static IReadOnlyList<long> ChannelsOf(SqliteConnection c, long id) =>
        c.Query<long>("SELECT sc.channel_id FROM service_channels sc JOIN channels ch ON ch.id=sc.channel_id WHERE sc.service_id=@id ORDER BY ch.name", new { id }).ToList();

    public sealed record Outcome(int Status, string? Refused, long? Id = null);

    // ---- Add service, Change service, Remove service: admins (the route checks) ----

    public Outcome Add(ServiceBody b, long by)
    {
        var (entry, error) = Checked(b, null);
        if (error is not null) return new(400, error);
        long id = 0; string? refused = null;
        store.Append(d =>
        {
            refused = Taken(d, entry!.Name, null);
            if (refused is not null) return [];
            id = d.NextId("members");             // its row in members, so its posts have an author (never a member: see 039_services.sql)
            return [new NewEvent($"service-{id}", "ServiceAdded", Data(id, entry), by)];
        });
        return refused is not null ? new(409, refused) : new(200, null, id);
    }

    public Outcome Change(long id, ServiceBody b, long by)
    {
        using (var c = db.Open()) if (Find(c, id) is not { Removed: false }) return new(404, "No such service.");
        var (entry, error) = Checked(b, id);
        if (error is not null) return new(400, error);
        string? refused = null;
        store.Append(d =>
        {
            refused = Taken(d, entry!.Name, id);
            return refused is not null ? [] : [new NewEvent($"service-{id}", "ServiceChanged", Data(id, entry), by)];
        });
        return refused is not null ? new(409, refused) : new(200, null, id);
    }

    public Outcome Remove(long id, long by)
    {
        using (var c = db.Open()) if (Find(c, id) is not { Removed: false }) return new(404, "No such service.");
        store.Append([new NewEvent($"service-{id}", "ServiceRemoved", new { serviceId = id }, by)]);
        return new(200, null, id);
    }

    sealed record Entry(string Name, string Preset, string Issuer, string Audience, Dictionary<string, string> Claims, long[] ChannelIds);

    static object Data(long id, Entry e) => new { serviceId = id, name = e.Name, preset = e.Preset, issuer = e.Issuer, audience = e.Audience, claims = e.Claims, channelIds = e.ChannelIds };

    static string? Taken(IDecisionContext d, string name, long? except) =>
        d.Scalar<int>("SELECT COUNT(*) FROM services WHERE removed=0 AND name=@name COLLATE NOCASE AND member_id IS NOT @except", new { name, except }) > 0
            ? $"There's already a service called {name}." : null;

    (Entry?, string?) Checked(ServiceBody b, long? id)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length == 0) return (null, "Give the service a name, like checkout-app CI.");
        if (name.Length > 60) return (null, "That name is too long (60 characters at most).");
        if (presets.Find(b.Preset) is not { } preset) return (null, "Pick where its tokens come from.");
        var issuer = preset.IssuerFixed ? preset.Issuer : (b.Issuer ?? "").Trim();
        if (issuer.Length == 0) return (null, "Add the issuer: the address its tokens come from.");
        if (!ServiceTokens.Allowed(issuer)) return (null, "The issuer is an https address, like https://ci.lumen.dev.");
        var audience = (b.Audience ?? "").Trim();
        if (audience.Length == 0) return (null, "Add the audience: this server's address.");
        var claims = (b.Claims ?? new()).Where(kv => preset.Fields.ContainsKey(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
            .OrderBy(kv => Array.IndexOf(ServicePresets.Fields, kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value!.Trim());
        // without one, any job that issuer signs a token for (anyone's, with this audience) could post
        if (claims.Count == 0) return (null, $"Name at least one of {string.Join(", ", preset.Fields.Keys)} to match.");
        if (claims.Values.Any(v => v.Length > 300)) return (null, "That value is too long (300 characters at most).");
        var channelIds = (b.ChannelIds ?? []).Distinct().ToArray();
        if (channelIds.Length == 0) return (null, "Pick at least one channel it may post in.");
        using var c = db.Open();
        foreach (var ch in channelIds)
        {
            var row = Q.Channel(c, ch);
            if (row is null) return (null, "That channel doesn't exist.");
            if (row.Kind != "text") return (null, $"#{row.Name} has no posts.");
        }
        return (new Entry(name, preset.Id, issuer, audience, claims, channelIds), null);
    }

    // ---- Post as a service: a job, with its own token ----

    public async Task<Outcome> Post(string? authorization, ServicePostBody? b, CancellationToken ct)
    {
        var token = authorization is { } h && h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : null;
        if (string.IsNullOrEmpty(token)) return new(401, "Send the job's OIDC token: Authorization: Bearer <token>.");
        if (ServiceTokens.IssuerOf(token) is not { } issuer) return new(401, "That isn't an OIDC token.");
        List<(ServiceRow Service, long[] Channels)> candidates;
        using (var c = db.Open())
            candidates = c.Query<ServiceRow>(Select + " WHERE issuer=@issuer AND removed=0 ORDER BY member_id", new { issuer })
                .Select(s => (s, ChannelsOf(c, s.Id).ToArray())).ToList();
        if (candidates.Count == 0) return new(401, "No service trusts tokens from that issuer.");

        var (said, invalid) = await tokens.Check(token, issuer, ct);
        if (said is null) return new(401, invalid!);

        // the service whose audience and every claim match; else the one it nearly matches (its issuer and at least one claim), to record why
        (ServiceRow Service, long[] Channels, string? Mismatch, int Matched)? best = null;
        foreach (var (s, chans) in candidates)
        {
            var (mismatch, matched) = Match(s, said);
            if (mismatch is null) { best = (s, chans, null, matched); break; }
            if (matched > 0 && (best is null || matched > best.Value.Matched)) best = (s, chans, mismatch, matched);
        }
        if (best is null) return new(401, "No service matches this token.");
        var (service, channels, why, _) = best.Value;
        var preset = presets.Find(service.Preset);
        var detail = Detail(preset, said);
        if (why is not null) return Refuse(service, why, detail, null);

        var name = (b?.Channel ?? "").Trim().TrimStart('#');
        long? channelId;
        using (var c = db.Open()) channelId = c.ExecuteScalar<long?>("SELECT id FROM channels WHERE name=@name AND kind='text'", new { name });
        if (channelId is null || !channels.Contains(channelId.Value)) return Refuse(service, $"it may not post in #{name}", detail, channelId);
        var body = (b?.Body ?? "").Trim();
        if (body.Length == 0) return new(400, "Send the text to post.");
        if (body.Length > MaxBody) return new(400, $"That's too long ({MaxBody:N0} characters at most).");
        var clientId = string.IsNullOrWhiteSpace(b?.ClientId) ? null : b.ClientId.Trim();
        if (clientId is { Length: > 64 }) return new(400, "That post's client id is too long (64 characters at most).");

        long postId = 0; bool elsewhere = false, deleted = false;
        store.Append(d =>
        {
            elsewhere = deleted = false;
            // sent again (a retried job): it is that post, and the answer is the first one's
            if (clientId is not null && d.Query<(long Id, long ChannelId, bool Deleted)>("SELECT id, channel_id, deleted FROM posts WHERE author_id=@a AND client_id=@clientId",
                    new { a = service.Id, clientId }).FirstOrDefault() is { Id: > 0 } sent)
            {
                postId = sent.Id; elsewhere = sent.ChannelId != channelId; deleted = sent.Deleted;
                return [];
            }
            postId = d.NextId("posts");
            return [new NewEvent($"channel-{channelId}", "MessagePosted", new
            {
                postId, channelId, threadId = (long?)null, body, mentions = Dispatcher.Mentions(body).ToArray(), clientId,
                service = detail,                       // what the token said about the job: shown as "from deploy.yml on main"
            }, service.Id)];
        });
        if (elsewhere) return new(409, "That post was already sent to another channel.");
        if (deleted) return new(410, "That post was deleted.");
        return new(200, null, postId);
    }

    Outcome Refuse(ServiceRow service, string reason, Dictionary<string, string> detail, long? channelId)
    {
        store.Append([new NewEvent($"service-{service.Id}", "ServiceRefused", new { serviceId = service.Id, reason, channelId, said = detail })]);
        return new(403, $"{service.Name} refused this token: {reason}.");
    }

    /// <summary>Whether a checked token matches a service: the first thing that doesn't (null when everything does), and how many claims did.</summary>
    (string? Mismatch, int Matched) Match(ServiceRow s, ServiceTokens.Checked said)
    {
        var preset = presets.Find(s.Preset);
        string? mismatch = said.Audiences.Contains(s.Audience) ? null : $"its audience {(said.Audiences.Count == 0 ? "is missing" : string.Join(", ", said.Audiences))}, not {s.Audience}";
        var matched = 0;
        foreach (var (field, want) in s.ClaimValues)
        {
            var got = preset?.Value(said.Claims, field);
            if (got == want) { matched++; continue; }
            mismatch ??= got is null ? $"the token has no {field}" : $"{field} {got} doesn't match {want}";
        }
        return (mismatch, matched);
    }

    /// <summary>What a token says about its job, as shown (the run, the ref, the workflow …); never the token.</summary>
    static Dictionary<string, string> Detail(ServicePresets.Preset? preset, ServiceTokens.Checked said)
    {
        var d = new Dictionary<string, string>();
        if (preset is null) return d;
        foreach (var f in ServicePresets.Fields)
            if (preset.Value(said.Claims, f) is { } v) d[f] = v.Length > 200 ? v[..200] : v;
        if (preset.Run is { } run && said.Claims.TryGetValue(run, out var r)) d["run"] = r.Length > 60 ? r[..60] : r;
        return d;
    }
}
