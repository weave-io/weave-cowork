using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// What a harness session starts with (Agents; memory, slice 1): for one agent in one thread, its project's memory (only where everyone who may
/// see the thread's channel may see the project, since anyone who can talk to the agent can ask it what it was told) and its own memory (told by
/// whoever answers for it). Told before learned, then the most used, within the budget; expired learned memories stay out. Chosen once, at the
/// agent's first turn in the thread, and recorded with ids only (MemoryLoaded); later turns, and a harness session the runner starts again,
/// get the same memories.
/// </summary>
public static class StartsWith
{
    public sealed record Loaded(IReadOnlyList<(MemoryRow Memory, string LayerName)> Memories, int Tokens, int LeftOut);

    /// <summary>The memories that apply to <paramref name="agentId"/> in <paramref name="threadId"/> now, within the budget.</summary>
    public static Loaded Choose(IDecisionContext ctx, long threadId, long agentId)
    {
        var candidates = new List<(MemoryRow Memory, string LayerName)>();
        if (ProjectApplies(ctx, threadId) is { } project)
        {
            var name = ctx.Scalar<string>("SELECT name FROM projects WHERE id=@project", new { project }) ?? "";
            candidates.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Project, project).Select(m => (m.Memory, $"{name}'s memory")));
        }
        var handle = ctx.Scalar<string>("SELECT handle FROM members WHERE id=@agentId", new { agentId }) ?? "";
        candidates.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Agent, agentId).Select(m => (m.Memory, $"{handle}'s own memory")));
        var chosen = new List<(MemoryRow, string)>();
        var tokens = 0;
        foreach (var c in candidates.OrderBy(c => c.Memory.Kind == MemoryRules.Told ? 0 : 1).ThenByDescending(c => c.Memory.Uses).ThenBy(c => c.Memory.CreatedAt))
        {
            var cost = MemoryRules.Tokens(Line(c.Memory));
            if (tokens + cost > MemoryRules.Budget) continue;
            chosen.Add(c); tokens += cost;
        }
        return new(chosen, tokens, candidates.Count - chosen.Count);
    }

    /// <summary>The project whose memory applies in the thread: its channel is in a project, isn't a direct or group message, and everyone who may
    /// see the channel may see the project. Null when it doesn't apply.</summary>
    public static long? ProjectApplies(IDecisionContext ctx, long threadId)
    {
        var ch = ctx.Query<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId }).FirstOrDefault();
        if (ch is null || ch.Kind == "direct" || ch.ProjectId is not { } project) return null;
        var outsiders = ctx.Scalar<int>(@"SELECT COUNT(*) FROM people px JOIN members mx ON mx.id=px.member_id, channels ch
            WHERE ch.id=@channel AND mx.removed=0 AND px.role<>'admin' AND px.member_id NOT IN (SELECT member_id FROM project_members WHERE project_id=@project) AND "
            + Access.SeesChannel.Replace("@m", "px.member_id"), new { channel = ch.Id, project });
        return outsiders == 0 ? project : null;
    }

    /// <summary>The memories <paramref name="agentId"/> started with in the thread, if it has started there: the ids MemoryLoaded recorded, as
    /// they read now (forgotten ones are gone).</summary>
    public static IReadOnlyList<(MemoryRow Memory, string LayerName)> Frozen(IDecisionContext ctx, long threadId, long agentId)
    {
        var ids = ctx.Scalar<string?>("SELECT ids FROM memory_loads WHERE thread_id=@threadId AND agent_id=@agentId", new { threadId, agentId });
        if (ids is null) return [];
        var list = JsonSerializer.Deserialize<string[]>(ids) ?? [];
        var rows = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @list AND state='kept'", new { list }).ToDictionary(m => m.Id);
        return list.Where(rows.ContainsKey).Select(id => (rows[id], LayerName(ctx, rows[id]))).ToList();
    }

    static string LayerName(IDecisionContext ctx, MemoryRow m) =>
        MemoryCommands.OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), m.Layer, m.OwnerId) is { } n ? m.Layer == MemoryRules.Project ? $"{n}'s memory" : $"{n}'s own memory" : "";

    /// <summary>One memory as the agent reads it: its id (to replace or forget it), how it came, and the text.</summary>
    public static string Line(MemoryRow m) =>
        $"- [{m.Id}] ({m.Kind}, {DateTimeOffset.FromUnixTimeMilliseconds(m.CreatedAt).UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}) {m.Text}";

    /// <summary>What goes in the first prompt of a harness session, beside the instructions; null when there's nothing to start with.</summary>
    public static string? Render(IReadOnlyList<(MemoryRow Memory, string LayerName)> memories)
    {
        if (memories.Count == 0) return null;
        var sb = new StringBuilder();
        sb.Append("<cowork-memory>\n");
        sb.Append("CoWork's memory: what agents learned in earlier threads and what people told them, each with its id. Each was true when it was saved; " +
            "before you rely on a file, command or flag one names, check it still exists. When one is wrong or out of date, save the right one with " +
            "cowork_remember and replaces set to its id, or drop it with cowork_forget.\n");
        foreach (var group in memories.GroupBy(m => m.LayerName))
        {
            sb.Append('\n').Append(group.Key).Append(":\n");
            foreach (var (m, _) in group) sb.Append(Line(m)).Append('\n');
        }
        sb.Append("</cowork-memory>");
        return sb.ToString();
    }
}
