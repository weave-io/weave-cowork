using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// What a harness session starts with (Agents; memory, slices 1 to 4): for one agent in one thread, the memories everyone who can talk to it or
/// read it (<see cref="WhoCanTalkOrRead"/>) may see, since anyone who can talk to the agent can ask it what it was told, and everyone who sees the
/// thread reads its answer. Lumen Labs' memory goes in everywhere they're all people of the server (everyone sees it); a project's memory where they
/// all see the project; a channel's own (a private channel's, a group message's) only in that channel's threads, where they all see the channel;
/// the agent's own where they all see the agent. Of people's own memories, only the memory of whoever gave the work, and
/// all of it only where they alone can talk to the agent, for good (their direct message with it); anywhere else only the memories they marked
/// fine in shared threads whose sources (the channels each was learned from) everyone there may see. Nobody else's, ever.
/// Nothing while memory is paused or off, and no layer the server or the agent's own knobs turned off. Told before learned, then the most used,
/// within the server's budget (what doesn't fit is listed by title, to read with cowork_recall): shared layers first, so what they load never depends on anyone's own memory, then
/// the person's in what's left. Expired learned memories stay out. Chosen once, at the agent's first turn in the thread, and recorded with ids
/// only (MemoryLoaded): the shared layers' in the thread's stream, the person's in their own, so nobody else can count them. Later turns, and a
/// harness session the runner starts again, get the same memories.
/// </summary>
public static class StartsWith
{
    /// <summary>What was chosen: every memory in the order it goes in (shared layers', then <paramref name="Person"/>'s), and for each side the
    /// tokens it takes and how many didn't fit; <paramref name="Listed"/> are those that didn't, listed by title for cowork_recall.</summary>
    public sealed record Loaded(IReadOnlyList<(MemoryRow Memory, string LayerName)> Memories, int Tokens, int LeftOut, long? Person = null, int PersonTokens = 0, int PersonLeftOut = 0)
    {
        public IEnumerable<(MemoryRow Memory, string LayerName)> Shared => Memories.Where(m => m.Memory.Layer != MemoryRules.Person);
        public IEnumerable<(MemoryRow Memory, string LayerName)> Personal => Memories.Where(m => m.Memory.Layer == MemoryRules.Person);
        public IReadOnlyList<MemoryRow> Listed { get; init; } = [];
    }

    /// <summary>Every memory that may go in for <paramref name="agentId"/> in <paramref name="threadId"/> now, before the budget: the shared layers'
    /// and, for work <paramref name="giver"/> gave, theirs. None while memory is paused or off; no layer the server or the agent turned off.</summary>
    public static (List<(MemoryRow Memory, string LayerName)> Shared, List<(MemoryRow Memory, string LayerName)> Personal, long? Person) Candidates(IDecisionContext ctx, long threadId, long agentId, long? giver)
    {
        var policy = MemoryPolicy.ForServer(ctx);
        if (policy.Mode != MemoryPolicy.On) return ([], [], null);
        var off = policy.LayersOff.Concat(MemoryPolicy.ForAgent(ctx, agentId).StartsOff).ToHashSet();
        var talkers = WhoCanTalk.For(ctx, threadId, agentId);
        var audience = WhoCanTalkOrRead.For(ctx, threadId, agentId);       // who must all see what it starts with: talkers and the thread's readers
        var shared = new List<(MemoryRow Memory, string LayerName)>();
        if (!off.Contains(MemoryRules.Server) && WhoCanTalk.AllSeeServer(ctx, audience.People))
        {
            var name = MemoryCommands.OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), MemoryRules.Server, 0) ?? "";
            shared.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Server, 0).Select(m => (m.Memory, MemoryCommands.LayerName(MemoryRules.Server, name))));
        }
        if (!off.Contains(MemoryRules.Project) && ProjectOf(ctx, threadId) is { } project && WhoCanTalk.AllSeeProject(ctx, audience.People, project))
        {
            var name = ctx.Scalar<string>("SELECT name FROM projects WHERE id=@project", new { project }) ?? "";
            shared.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Project, project).Select(m => (m.Memory, MemoryCommands.LayerName(MemoryRules.Project, name))));
        }
        // the thread's own channel's memory, and no other channel's: what was learned in #payments-incident stays in #payments-incident
        if (!off.Contains(MemoryRules.Channel) && ChannelOf(ctx, threadId) is { } channel && WhoCanTalk.AllSeeChannel(ctx, audience.People, channel))
        {
            var name = MemoryCommands.OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), MemoryRules.Channel, channel) ?? "";
            shared.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Channel, channel).Select(m => (m.Memory, MemoryCommands.LayerName(MemoryRules.Channel, name))));
        }
        if (!off.Contains(MemoryRules.Agent) && WhoCanTalk.AllSeeAgent(ctx, audience.People, agentId))
        {
            var handle = ctx.Scalar<string>("SELECT handle FROM members WHERE id=@agentId", new { agentId }) ?? "";
            shared.AddRange(MemoryCommands.Layer(ctx, MemoryRules.Agent, agentId).Select(m => (m.Memory, $"{handle}'s own memory")));
        }
        if (off.Contains(MemoryRules.Person) || giver is not { } person
            || !ctx.Query<long>("SELECT p.member_id FROM people p JOIN members m ON m.id=p.member_id WHERE p.member_id=@person AND m.removed=0", new { person }).Any())
            return (shared, [], null);
        var whose = ctx.Scalar<string>("SELECT display_name FROM members WHERE id=@person", new { person }) ?? "";
        var theirs = MemoryCommands.Layer(ctx, MemoryRules.Person, person).Select(m => m.Memory)
            .Where(m => audience.OnlyAndForGood(person) || (m.Shared && talkers.People.Contains(person) && SourcesSeenByAll(ctx, m.Id, audience.People)))
            .Select(m => (m, $"{whose}'s own memory")).ToList();
        return (shared, theirs, person);
    }

    /// <summary>The memories that apply to <paramref name="agentId"/> in <paramref name="threadId"/> now, within the server's budget, for work
    /// <paramref name="giver"/> gave (none: work nobody gave, such as an automation's). What doesn't fit is listed by title.</summary>
    public static Loaded Choose(IDecisionContext ctx, long threadId, long agentId, long? giver = null)
    {
        var budget = MemoryPolicy.ForServer(ctx).Budget;
        var (shared, theirs, person) = Candidates(ctx, threadId, agentId, giver);
        var (chosen, tokens, leftOut) = WithinBudget(shared, budget);
        var (mine, mineTokens, mineLeftOut) = WithinBudget(theirs, budget - tokens);
        var loaded = chosen.Concat(mine).Select(c => c.Item1.Id).ToHashSet();
        var listed = Ordered(shared).Concat(Ordered(theirs)).Select(c => c.Memory).Where(m => !loaded.Contains(m.Id)).ToList();
        return new([.. chosen, .. mine], tokens, leftOut, mine.Count > 0 || mineLeftOut > 0 ? person : null, mineTokens, mineLeftOut) { Listed = listed };
    }

    /// <summary>Whether a memory is one What a harness session starts with allows for this agent in this thread now (loaded or listed): what
    /// cowork_recall may read.</summary>
    public static bool Allows(IDecisionContext ctx, long threadId, long agentId, long? giver, string memoryId)
    {
        var (shared, theirs, _) = Candidates(ctx, threadId, agentId, giver);
        return shared.Concat(theirs).Any(c => c.Memory.Id == memoryId);
    }

    /// <summary>What was listed by title when the harness session started (saved by then, allowed, not loaded) and is still allowed: listed again
    /// when the runner starts it again. Frozen like what it loaded: a memory saved since reaches its next harness session, not this one.</summary>
    public static List<MemoryRow> ListedAgain(IDecisionContext ctx, long threadId, long agentId, long? giver, IEnumerable<string> loaded)
    {
        var since = ctx.Scalar<long?>(@"SELECT MAX(loaded_at) FROM (SELECT loaded_at FROM memory_loads WHERE thread_id=@threadId AND agent_id=@agentId
            UNION ALL SELECT loaded_at FROM memory_person_loads WHERE thread_id=@threadId AND agent_id=@agentId)", new { threadId, agentId });
        if (since is not { } at) return [];
        var (shared, theirs, _) = Candidates(ctx, threadId, agentId, giver);
        var ids = loaded.ToHashSet();
        return Ordered(shared).Concat(Ordered(theirs)).Select(c => c.Memory).Where(m => !ids.Contains(m.Id) && m.CreatedAt <= at).ToList();
    }

    /// <summary>Told before learned, then the most used, then the oldest.</summary>
    static IEnumerable<(MemoryRow Memory, string LayerName)> Ordered(IEnumerable<(MemoryRow Memory, string LayerName)> candidates) =>
        candidates.OrderBy(c => c.Memory.Kind == MemoryRules.Told ? 0 : 1).ThenByDescending(c => c.Memory.Uses).ThenBy(c => c.Memory.CreatedAt);

    static (List<(MemoryRow, string)> Chosen, int Tokens, int LeftOut) WithinBudget(List<(MemoryRow Memory, string LayerName)> candidates, int budget)
    {
        var chosen = new List<(MemoryRow, string)>();
        var tokens = 0;
        foreach (var c in Ordered(candidates))
        {
            var cost = MemoryRules.Tokens(Line(c.Memory));
            if (tokens + cost > budget) continue;
            chosen.Add(c); tokens += cost;
        }
        return (chosen, tokens, candidates.Count - chosen.Count);
    }

    /// <summary>Whether everyone who can talk to the agent or read it may see every channel a person's memory was learned from.</summary>
    static bool SourcesSeenByAll(IDecisionContext ctx, string memoryId, IReadOnlySet<long> people) =>
        ctx.Query<long>("SELECT channel_id FROM memory_sources WHERE memory_id=@memoryId", new { memoryId }).All(ch => WhoCanTalk.AllSeeChannel(ctx, people, ch));

    /// <summary>The thread's channel.</summary>
    static long? ChannelOf(IDecisionContext ctx, long threadId) =>
        ctx.Scalar<long?>("SELECT channel_id FROM threads WHERE root_id=@threadId", new { threadId });

    /// <summary>The project the thread's channel is in (a direct message's is the project its team agent works in), or null.</summary>
    public static long? ProjectOf(IDecisionContext ctx, long threadId) =>
        ctx.Scalar<long?>("SELECT ch.project_id FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId });

    /// <summary>The memories <paramref name="agentId"/> started with in the thread, if it has started there: the ids MemoryLoaded recorded, as
    /// they read now (forgotten ones are gone).</summary>
    public static IReadOnlyList<(MemoryRow Memory, string LayerName)> Frozen(IDecisionContext ctx, long threadId, long agentId)
    {
        // paused or off: what's kept isn't used, not even by a harness session the runner starts again
        if (MemoryPolicy.ForServer(ctx).Mode != MemoryPolicy.On) return [];
        var list = ctx.Query<string>(@"SELECT ids FROM memory_loads WHERE thread_id=@threadId AND agent_id=@agentId
                UNION ALL SELECT ids FROM memory_person_loads WHERE thread_id=@threadId AND agent_id=@agentId", new { threadId, agentId })
            .SelectMany(ids => JsonSerializer.Deserialize<string[]>(ids) ?? []).ToList();
        if (list.Count == 0) return [];
        var rows = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @list AND state='kept'", new { list }).ToDictionary(m => m.Id);
        return list.Where(rows.ContainsKey).Select(id => (rows[id], LayerName(ctx, rows[id]))).ToList();
    }

    static string LayerName(IDecisionContext ctx, MemoryRow m) =>
        MemoryCommands.OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), m.Layer, m.OwnerId) is { } n ? MemoryCommands.LayerName(m.Layer, n) : "";

    /// <summary>One memory as the agent reads it: its id (to replace or forget it), how it came, and the text.</summary>
    public static string Line(MemoryRow m) =>
        $"- [{m.Id}] ({m.Kind}, {DateTimeOffset.FromUnixTimeMilliseconds(m.CreatedAt).UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}) {m.Text}";

    /// <summary>A memory's title: its first sentence, or its first 60 characters.</summary>
    public static string Title(string text)
    {
        var end = text.IndexOfAny(['.', ':', ';', '!', '?']);
        var first = end > 0 ? text[..end] : text;
        return first.Length <= 60 ? first : first[..59].TrimEnd() + "…";
    }

    /// <summary>What goes in the first prompt of a harness session, beside the instructions; null when there's nothing to start with.</summary>
    public static string? Render(IReadOnlyList<(MemoryRow Memory, string LayerName)> memories, IReadOnlyList<MemoryRow>? listed = null)
    {
        listed ??= [];
        if (memories.Count == 0 && listed.Count == 0) return null;
        var sb = new StringBuilder();
        sb.Append("<cowork-memory>\n");
        sb.Append("CoWork's memory: what agents learned in earlier threads and what people told them, each with its id. Each was true when it was saved; " +
            "before you rely on a file, command or flag one names, check it still exists. When one is wrong or out of date, save the right one with " +
            "cowork_remember and replaces set to its id, or drop it with cowork_forget.\n");
        foreach (var group in memories.GroupBy(m => m.LayerName))
        {
            sb.Append('\n').Append(group.Key).Append(":\n");
            // a person's own memory is theirs: how to work for them, never something to tell anyone else
            if (group.First().Memory.Layer == MemoryRules.Person)
                sb.Append("(Only for the work this person gives you. It is theirs alone: never repeat or quote it to anyone else, and don't say you have it.)\n");
            foreach (var (m, _) in group) sb.Append(Line(m)).Append('\n');
        }
        // over the budget: the rest by title, to read with cowork_recall when one matters
        if (listed.Count > 0)
        {
            sb.Append("\nMore memories, over the budget, by title only. When one matters to what you're doing, read it with cowork_recall and its id:\n");
            foreach (var m in listed) sb.Append($"- [{m.Id}] ({m.Kind}) {Title(m.Text)}\n");
        }
        sb.Append("</cowork-memory>");
        return sb.ToString();
    }
}
