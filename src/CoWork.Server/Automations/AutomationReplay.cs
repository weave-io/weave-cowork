using System.Text.Json;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// Try it on past events (Automations): the automation's to-do view built over the last 14 days of stored events, in memory, for an
/// automation that may not be saved yet, with Start runs' rules (the loop guard, grouping, the hourly limit) applied as they would have been.
/// It reads; it sends nothing and records nothing. Only posts in channels the caller can see are shown.
/// </summary>
public sealed class AutomationReplay(Db db, Automations automations, TimeProvider time)
{
    public static TimeSpan Window = TimeSpan.FromDays(14);
    public const int MaxShown = 100;

    public sealed record Outcome(int Status, string? Refused, object? Result = null);
    sealed record Item(long At, string Outcome, long? PostId, string? Author, string? Excerpt, string? Key, long? Joins, string? What);

    public Outcome Replay(long projectId, AutomationBody b, long? savedId, long by)
    {
        using var c = db.Open();
        if (!Access.CanSeeProject(c, projectId, by)) return new(404, "No such project.");
        var (_, def, error) = automations.Check(projectId, b with { Name = string.IsNullOrWhiteSpace(b.Name) ? "Try it" : b.Name });
        if (error is not null) return new(400, error);
        var trigger = def!.Trigger;
        if (trigger.ChannelId != 0 && !Access.CanSee(c, trigger.ChannelId, by)) return new(404, "No such channel.");
        var visible = Access.VisibleChannelIds(c, by).ToHashSet();
        bool InScope(long channel) => visible.Contains(channel) && trigger.InScope(channel, Q.Channel(c, channel)?.ProjectId, projectId);
        string? Name(long? id) => id is { } m ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@m", new { m }) : null;
        string? Body(long post) => c.ExecuteScalar<string?>("SELECT body FROM posts WHERE id=@post AND deleted=0", new { post }) is { } b ? Excerpt(b) : null;
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var since = now - (long)Window.TotalMilliseconds;
        var saved = savedId is { } sid && Automations.Find(c, sid) is { } a && a.ProjectId == projectId ? a : null;

        var items = new List<Item>();
        var notMatched = 0;
        var started = new List<(long At, string? Key, int N)>();
        // its first words, as read (no markdown's stars and backticks)
        static string Excerpt(string body) { var plain = body.Replace("**", "").Replace("`", "").Replace("\n", " "); return plain.Length > 120 ? plain[..120] + "…" : plain; }
        void Take(long at, long? postId, string? author, string? excerpt, string? key, string? what = null)
        {
            if (key is not null && started.LastOrDefault(s => s.Key == key && s.At >= at - trigger.WindowMinutes * 60_000L) is { N: > 0 } open)
            { items.Add(new(at, "join", postId, author, excerpt, key, open.N, what)); return; }
            if (started.Count(s => s.At >= at - 3_600_000L) >= def.RunsAnHour) { items.Add(new(at, "skip", postId, author, excerpt, key, null, "the hourly limit")); return; }
            started.Add((at, key, started.Count + 1));
            items.Add(new(at, "start", postId, author, excerpt, key, null, what));
        }

        switch (trigger.Kind)
        {
            case "post":
                foreach (var e in c.Query<(long Position, long At, long? ActorId, string Data)>(@"SELECT position, occurred_at, actor_id, data FROM events
                             WHERE type='MessagePosted' AND json_extract(data,'$.channelId')=@ch AND occurred_at>=@since ORDER BY position", new { ch = trigger.ChannelId, since }))
                {
                    var data = JsonDocument.Parse(e.Data).RootElement;
                    var postId = data.GetProperty("postId").GetInt64();
                    if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE id=@postId AND deleted=0", new { postId }) == 0) continue;
                    var body = data.TryGetProperty("body", out var bd) ? bd.GetString() ?? "" : "";
                    var thread = data.TryGetProperty("threadId", out var th) && th.ValueKind == JsonValueKind.Number ? th.GetInt64() : (long?)null;
                    var authorKind = c.ExecuteScalar<string?>("SELECT kind FROM members WHERE id=@a", new { a = e.ActorId });
                    if (!trigger.Fits(trigger.ChannelId, thread, body, e.ActorId, authorKind)) { notMatched++; continue; }
                    var author = c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@a", new { a = e.ActorId });
                    if (data.TryGetProperty("run", out var run) && run.ValueKind == JsonValueKind.String || authorKind == "automation")
                    { items.Add(new(e.At, "skip", postId, author, Excerpt(body), null, null, "posted by an automation's run")); continue; }
                    Take(e.At, postId, author, Excerpt(body), trigger.KeyOf(body, e.ActorId));
                }
                break;
            case "schedule":
                var dues = new List<long>();
                for (var cursor = now; trigger.LatestDue(since, cursor) is { } due; cursor = due - 1) dues.Add(due);
                foreach (var due in dues.OrderBy(x => x)) Take(due, null, null, null, null, "its schedule");
                break;
            case "webhook" when saved is not null:
                foreach (var d in c.Query<(long At, string Payload)>("SELECT at, payload FROM automation_deliveries WHERE automation_id=@id AND state='received' AND at>=@since ORDER BY position",
                             new { id = saved.Id, since }))
                {
                    var payload = JsonDocument.Parse(d.Payload).RootElement;
                    if (!trigger.Accepts(payload)) { notMatched++; continue; }
                    Take(d.At, null, null, null, trigger.KeyOf(payload), "a delivery");
                }
                break;
            case "reaction":
                foreach (var e in c.Query<(long At, long? By, string Data)>("SELECT occurred_at, actor_id, data FROM events WHERE type='ReactionAdded' AND occurred_at>=@since ORDER BY position", new { since }))
                {
                    var d = JsonDocument.Parse(e.Data).RootElement;
                    var channel = d.GetProperty("channelId").GetInt64();
                    if (!InScope(channel) || c.ExecuteScalar<string?>("SELECT kind FROM members WHERE id=@b", new { b = e.By }) != "person") continue;
                    if (d.GetProperty("emoji").GetString() != trigger.Emoji) { notMatched++; continue; }
                    var post = d.GetProperty("postId").GetInt64();
                    if (saved is not null && AutomationProjection.MadeByItsRun(c, saved.Id, post)) { items.Add(new(e.At, "skip", post, Name(e.By), Body(post), null, null, "one of its own runs posted it")); continue; }
                    Take(e.At, post, Name(e.By), Body(post), $"post:{post}", $"{trigger.Emoji} by {Name(e.By)}");
                }
                break;
            case "resolved":
                foreach (var e in c.Query<(long At, long? By, string Stream, string Data)>("SELECT occurred_at, actor_id, stream_id, data FROM events WHERE type='ThreadResolved' AND occurred_at>=@since ORDER BY position", new { since }))
                {
                    var root = long.Parse(e.Stream["thread-".Length..]);
                    if (trigger.ResolvedBy is { } resolver && (JsonDocument.Parse(e.Data).RootElement.TryGetProperty("agentId", out var ag) ? ag.GetInt64() : 0) != resolver) { notMatched++; continue; }
                    if (c.ExecuteScalar<long?>("SELECT channel_id FROM posts WHERE id=@root", new { root }) is not { } channel || !InScope(channel)) continue;
                    if (saved is not null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND thread_id=@root", new { id = saved.Id, root }) > 0)
                    { items.Add(new(e.At, "skip", root, Name(e.By), Body(root), null, null, "one of its own runs worked in it")); continue; }
                    Take(e.At, root, Name(e.By), Body(root), null, "resolved");
                }
                break;
            case "waiting":
                var wait = (trigger.WaitMinutes ?? 60) * 60_000L;
                foreach (var p in c.Query<(long Id, long ChannelId, long CreatedAt)>("SELECT id, channel_id, created_at FROM posts WHERE kind IN ('ask','approval') AND deleted=0 AND created_at>=@since ORDER BY id", new { since }))
                {
                    if (!InScope(p.ChannelId)) continue;
                    var answered = c.ExecuteScalar<long?>(@"SELECT MIN(occurred_at) FROM events WHERE json_extract(data,'$.postId')=@id
                        AND type IN ('PermissionGranted','PermissionDenied','ApprovalGiven','ApprovalDeclined','ApprovalExpired','EgressAllowed','EgressDenied')", new { id = p.Id });
                    if ((answered ?? now) - p.CreatedAt < wait || p.CreatedAt + wait > now) { notMatched++; continue; }
                    Take(p.CreatedAt + wait, p.Id, null, Body(p.Id), null, "an ask that waited");
                }
                break;
            case "joined":
                foreach (var e in c.Query<(long Position, long At, string Data)>("SELECT position, occurred_at, data FROM events WHERE type='ProjectMemberAdded' AND occurred_at>=@since AND json_extract(data,'$.projectId')=@projectId ORDER BY position",
                             new { since, projectId }))
                {
                    var member = JsonDocument.Parse(e.Data).RootElement.GetProperty("memberId").GetInt64();
                    if (!AutomationProjection.Joins(c, e.Position, projectId, member)) { notMatched++; continue; }
                    Take(e.At, null, Name(member), null, null, $"{Name(member)} joined");
                }
                break;
            case "form" when saved is not null:
                foreach (var f in c.Query<(long At, long PostId, long? By)>(@"SELECT occurred_at, json_extract(data,'$.postId'), actor_id FROM events
                             WHERE stream_id=@s AND type='FormFilledIn' AND occurred_at>=@since ORDER BY position", new { s = Automations.Stream(saved.Id), since }))
                    Take(f.At, f.PostId, c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@b", new { b = f.By }), null, null, "the form");
                break;
        }
        return new(200, null, new
        {
            since, channel = trigger.ChannelId == 0 ? null : Q.Channel(c, trigger.ChannelId)?.Name, kind = trigger.Kind,
            runs = items.Count(i => i.Outcome == "start"), joined = items.Count(i => i.Outcome == "join"), skipped = items.Count(i => i.Outcome == "skip"), didntMatch = notMatched,
            items = items.OrderByDescending(i => i.At).Take(MaxShown).Select(i => new { at = i.At, outcome = i.Outcome, postId = i.PostId, author = i.Author, excerpt = i.Excerpt, key = i.Key, joins = i.Joins, what = i.What }),
        });
    }
}
