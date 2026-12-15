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
        if (!Access.CanSee(c, trigger.ChannelId, by)) return new(404, "No such channel.");
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var since = now - (long)Window.TotalMilliseconds;
        var saved = savedId is { } sid && Automations.Find(c, sid) is { } a && a.ProjectId == projectId ? a : null;

        var items = new List<Item>();
        var notMatched = 0;
        var started = new List<(long At, string? Key, int N)>();
        // its first words, as read (no markdown's stars and backticks)
        string Excerpt(string body) { var plain = body.Replace("**", "").Replace("`", "").Replace("\n", " "); return plain.Length > 120 ? plain[..120] + "…" : plain; }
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
            case "form" when saved is not null:
                foreach (var f in c.Query<(long At, long PostId, long? By)>(@"SELECT occurred_at, json_extract(data,'$.postId'), actor_id FROM events
                             WHERE stream_id=@s AND type='FormFilledIn' AND occurred_at>=@since ORDER BY position", new { s = Automations.Stream(saved.Id), since }))
                    Take(f.At, f.PostId, c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@b", new { b = f.By }), null, null, "the form");
                break;
        }
        return new(200, null, new
        {
            since, channel = Q.Channel(c, trigger.ChannelId)?.Name, kind = trigger.Kind,
            runs = items.Count(i => i.Outcome == "start"), joined = items.Count(i => i.Outcome == "join"), skipped = items.Count(i => i.Outcome == "skip"), didntMatch = notMatched,
            items = items.OrderByDescending(i => i.At).Take(MaxShown).Select(i => new { at = i.At, outcome = i.Outcome, postId = i.PostId, author = i.Author, excerpt = i.Excerpt, key = i.Key, joins = i.Joins, what = i.What }),
        });
    }
}
