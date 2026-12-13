using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>What a team agent may reach in one task, as its thread's header shows it (the access chip and its list): from Access per task, and
/// the project's standing access it hasn't used yet. Each item: the resource, the level, its state (standing, granted, asking, refused,
/// ended), why, who decided and when, and through which connection.</summary>
public static class TaskAccessView
{
    public sealed record Item(string Resource, string Level, string State, string? Because, string? Scope, string? Why, string? By, long? At, string? Through, string? WaitingFor, string? EndedBecause = null, IReadOnlyList<string>? Pushed = null);

    public static List<Item> Of(SqliteConnection c, long thread, long agent, ConnectionKinds kinds)
    {
        var company = c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='server_name'") ?? "the company";
        var possessive = company.EndsWith('s') ? company + "'" : company + "'s";
        string? Through(long? connection) =>
            connection is null ? null : c.ExecuteScalar<string?>("SELECT kind FROM connections WHERE id=@connection", new { connection }) is { } k ? $"{possessive} {kinds.Find(k)?.Name ?? k}" : null;
        string? Name(long? id) => id is null ? null : c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@id", new { id });
        var rows = c.Query<AccessRow>("SELECT * FROM task_access WHERE thread_id=@thread AND agent_id=@agent ORDER BY requested_at", new { thread, agent }).ToList();
        // one line per resource and level: the latest request's
        var items = rows.GroupBy(r => (r.Resource.ToLowerInvariant(), r.Level)).Select(g => g.Last())
            .Select(r => new Item(r.Resource, r.Level, r.State, r.Because, r.Scope, r.Why, Name(r.DecidedBy), r.DecidedAt ?? r.RequestedAt, Through(r.ConnectionId),
                r.State == "asking" ? Name(c.ExecuteScalar<long?>("SELECT json_extract(meta,'$.ownerId') FROM posts WHERE id=@p", new { p = r.AskPostId })) : null, r.EndedBecause))
            .ToList();
        // a write that covers a read: the read's line goes
        items.RemoveAll(i => i.Level == "read" && items.Any(w => w.Level == "write" && w.State == i.State && string.Equals(w.Resource, i.Resource, StringComparison.OrdinalIgnoreCase)));
        foreach (var (host, resource) in c.Query<(string, string)>(@"SELECT s.host, s.resource FROM standing_access s JOIN channels ch ON ch.project_id=s.project_id
                JOIN threads th ON th.channel_id=ch.id WHERE th.root_id=@thread ORDER BY s.workspace_id", new { thread }))
        {
            if (items.Any(i => string.Equals(i.Resource, resource, StringComparison.OrdinalIgnoreCase))) continue;
            var kind = kinds.ForGitHost(host);
            var through = kind is null ? null : c.QueryFirstOrDefault<long?>("SELECT id FROM connections WHERE kind=@k AND removed_at IS NULL AND lower(account)=lower(@owner)",
                new { k = kind.Id, owner = resource.Split('/')[0] });
            if (through is null) continue;          // no connection reaches it: nothing to show as reachable
            items.Add(new Item(resource, "write", "standing", "standing", null, null, null, null, Through(through), null));
        }
        // the branches it pushed to each, and for whom (BranchPushed)
        var pushes = c.Query<(string Resource, string Branch, string Commit, long? AskedBy)>("SELECT resource, branch, commit_id, asked_by FROM task_pushes WHERE thread_id=@thread AND agent_id=@agent ORDER BY position",
            new { thread, agent }).ToList();
        return items.Select(i => pushes.Any(p => string.Equals(p.Resource, i.Resource, StringComparison.OrdinalIgnoreCase))
            ? i with { Pushed = pushes.Where(p => string.Equals(p.Resource, i.Resource, StringComparison.OrdinalIgnoreCase)).GroupBy(p => p.Branch).Select(g => g.Last())
                .Select(p => $"pushed {p.Branch} at {p.Commit[..Math.Min(7, p.Commit.Length)]}{(Name(p.AskedBy) is { } who ? $", asked by {who}" : "")}").ToList() }
            : i).ToList();
    }
}
