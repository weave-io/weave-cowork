using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// What a refused or unreachable mention says to the two people it matters to (decided 12 December 2026): the private line whoever asked sees
/// under their post, and the request whoever can fix it sees in their inbox. Read from <see cref="RefusalProjection"/>'s `refusals`.
/// Who may fix one is who may do the fix now, through the same rules as the settings screens: the button runs that screen's command.
/// </summary>
public static class Refusals
{
    public sealed class Row
    {
        public long Position { get; set; } public string Reason { get; set; } = ""; public long AgentId { get; set; } public long AskerId { get; set; }
        public long PostId { get; set; } public long ChannelId { get; set; } public long? ProjectId { get; set; } public long OccurredAt { get; set; }
        public long? FixedBy { get; set; } public long? FixedAt { get; set; }
    }

    const string Columns = "r.position, r.reason, r.agent_id, r.asker_id, r.post_id, r.channel_id, r.project_id, r.occurred_at, r.fixed_by, r.fixed_at";

    /// <summary>The private lines <paramref name="me"/> hasn't closed, under their posts in <paramref name="channelId"/> (its threads too).</summary>
    public static List<Row> LinesFor(SqliteConnection c, long me, long channelId) =>
        c.Query<Row>($@"SELECT {Columns} FROM refusals r JOIN posts p ON p.id = r.post_id AND p.deleted = 0
            WHERE r.asker_id=@me AND r.channel_id=@channelId AND r.closed=0 ORDER BY r.position", new { me, channelId }).ToList();

    /// <summary>The requests waiting for <paramref name="me"/>: refusals since requests began that nobody has fixed, that they haven't put off,
    /// and that they may fix. Asked again about the same thing by the same person, it's one request, the latest.</summary>
    public static List<Row> RequestsFor(SqliteConnection c, long me)
    {
        var rows = c.Query<Row>($@"SELECT {Columns} FROM refusals r JOIN posts p ON p.id = r.post_id AND p.deleted = 0
            WHERE r.fixed_at IS NULL AND r.reason <> 'runner'
              AND r.position > COALESCE((SELECT value FROM refusal_settings WHERE key='baseline'), 0)
              AND r.position NOT IN (SELECT refusal FROM refusal_dismissals WHERE person_id=@me)
            ORDER BY r.position DESC", new { me }).ToList();
        return rows.Where(r => MayFix(c, r, me))
            .GroupBy(r => (r.Reason, r.AgentId, r.AskerId, r.ProjectId, r.Reason == "channel" ? r.ChannelId : 0)).Select(g => g.First()).ToList();
    }

    /// <summary>Whether <paramref name="me"/> may do what the request asks for, by the rules of the command its button runs.</summary>
    public static bool MayFix(SqliteConnection c, Row r, long me)
    {
        if (!Access.IsActivePerson(c, me)) return false;
        var agent = Q.Member(c, r.AgentId);
        if (agent is null || agent.Removed) return false;
        switch (r.Reason)
        {
            case "owner":       // the grant: its owner (or, for an agent with none, an admin)
                return agent.OwnerId is { } owner ? owner == me : Access.IsAdmin(c, me);
            case "members":     // add the person to the project: its leads (or, for a project with none, an admin)
                return r.ProjectId is { } p && (Access.IsLead(c, p, me) || (!Leads(c, p).Any() && Access.IsAdmin(c, me)));
            case "project":     // add the agent to the project: a lead who owns it, or an admin
                return r.ProjectId is { } q && Access.CanSeeProject(c, q, me) && ((agent.OwnerId == me && Access.IsLead(c, q, me)) || Access.IsAdmin(c, me));
            case "channel":     // add the agent to the channel: whoever manages it
                return Q.Channel(c, r.ChannelId) is { } ch && Access.CanManage(c, ch, me);
            case "direct":      // let the person give it work in this direct or group message: its owner, who is in it
                return agent.OwnerId == me && Access.IsChannelMember(c, r.ChannelId, me);
            default: return false;
        }
    }

    /// <summary>Why the agent didn't take it, in one sentence.</summary>
    public static string Says(SqliteConnection c, Row r)
    {
        var agent = Handle(c, r.AgentId);
        return r.Reason switch
        {
            "owner" => $"{agent} didn't take this: in {Project(c, r.ProjectId)} it only takes work from {Owner(c, r.AgentId)}.",
            "members" => $"{agent} didn't take this: it only takes work from {Project(c, r.ProjectId)}'s members.",
            "project" => $"{agent} isn't in {Project(c, r.ProjectId)}, so it didn't see this.",
            "channel" => $"{agent} isn't in #{Q.Channel(c, r.ChannelId)?.Name}, so it didn't see this.",
            "direct" => $"{agent} didn't take this: in direct messages it only takes work from {Owner(c, r.AgentId)}.",
            _ => $"{agent} has no runner yet, so it can't take work.",
        };
    }

    /// <summary>Who has been asked to fix it, by name (the person who asked is never named: they can see it in their own inbox).</summary>
    public static string Asked(SqliteConnection c, Row r)
    {
        var agent = Q.Member(c, r.AgentId);
        string Have(IEnumerable<long> people, string what, string otherwise)
        {
            var names = people.Where(p => p != r.AskerId).Distinct().Select(p => Name(c, p)).ToList();
            if (names.Count == 0) return otherwise;
            var who = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
            return $"{who} {(names.Count == 1 ? "has" : "have")} been asked {what}.";
        }
        switch (r.Reason)
        {
            case "owner":
                return Have(agent?.OwnerId is { } o ? new[] { o } : Array.Empty<long>(), "to let others give it work", "An admin has been asked to let others give it work.");
            case "members":
                return Have(r.ProjectId is { } p ? Leads(c, p) : Array.Empty<long>(), "to add you", "An admin has been asked to add you.");
            case "direct":
                return Have(agent?.OwnerId is { } d ? new[] { d } : Array.Empty<long>(), "to let you give it work here", "Its owner has been asked to let you give it work here.");
            case "project":
                return Have(agent?.OwnerId is { } owner && r.ProjectId is { } q && Access.IsLead(c, q, owner) ? new[] { owner } : Array.Empty<long>(), "to add it", "An admin has been asked to add it.");
            case "channel":
            {
                var ch = Q.Channel(c, r.ChannelId);
                return Have(ch is not null && Access.IsActivePerson(c, ch.CreatorId) ? new[] { ch.CreatorId } : Array.Empty<long>(), "to add it",
                    $"Whoever manages #{ch?.Name} has been asked to add it.");
            }
            default:
                return agent?.OwnerId is { } owns ? $"{Name(c, owns)} can connect one." : "An admin can connect one.";
        }
    }

    /// <summary>What changed, once someone fixed it.</summary>
    public static string Fixed(SqliteConnection c, Row r)
    {
        var agent = Handle(c, r.AgentId); var by = r.FixedBy is { } f ? Name(c, f) : "Someone";
        return r.Reason switch
        {
            "owner" => $"{by} let {agent} take work from anyone in {Project(c, r.ProjectId)}.",
            "members" => $"{by} added you to {Project(c, r.ProjectId)}.",
            "project" => $"{by} added {agent} to {Project(c, r.ProjectId)}.",
            "channel" => $"{by} added {agent} to #{Q.Channel(c, r.ChannelId)?.Name}.",
            "direct" => $"{by} let {agent} take work from you here.",
            _ => $"{agent} has a runner now.",
        };
    }

    static long[] Leads(SqliteConnection c, long project) =>
        c.Query<long>("SELECT pm.member_id FROM project_members pm JOIN members m ON m.id = pm.member_id WHERE pm.project_id=@project AND pm.role='lead' AND m.removed=0 ORDER BY pm.member_id", new { project }).ToArray();
    static string Name(SqliteConnection c, long id) => Q.Member(c, id)?.DisplayName ?? "Someone";
    static string Handle(SqliteConnection c, long id) => Q.Member(c, id)?.Handle ?? "The agent";
    static string Owner(SqliteConnection c, long agent) => Q.Member(c, agent)?.OwnerId is { } o ? Name(c, o) : "its owner";
    static string Project(SqliteConnection c, long? id) => c.ExecuteScalar<string?>("SELECT name FROM projects WHERE id=@id", new { id }) ?? "this project";
}
