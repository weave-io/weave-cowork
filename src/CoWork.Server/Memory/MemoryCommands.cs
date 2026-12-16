using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One memory, as Memory layers keeps it.</summary>
public sealed class MemoryRow
{
    public string Id { get; set; } = "";
    public string Layer { get; set; } = "";
    public long OwnerId { get; set; }
    public string Kind { get; set; } = "";
    public string Text { get; set; } = "";
    public string? How { get; set; }
    public long SavedBy { get; set; }
    public long? ToldBy { get; set; }
    public long? ThreadId { get; set; }
    public long? ChannelId { get; set; }
    public long? PostId { get; set; }
    public int? Lifetime { get; set; }
    public int Relearned { get; set; }
    public long Since { get; set; }
    public int Uses { get; set; }
    public string State { get; set; } = "kept";
    public string? ReplacedBy { get; set; }
    public long CreatedAt { get; set; }
}

/// <summary>Remember: what to keep, in which layer, by whom. The layer is decided before this (where it was learned, or the memory page's);
/// <paramref name="ThreadId"/> and <paramref name="ChannelId"/> are where it was learned, and an agent's save there gets a card.</summary>
public sealed record Remember(string Layer, long OwnerId, string Kind, string Text, string? How, long SavedBy, long? ToldBy, long? Behalf,
    long? ThreadId = null, long? ChannelId = null, string? Replaces = null, string? Turn = null);

/// <summary>What came of Remember: the memory saved (or the one that already said it), the one it replaced, or why nothing was saved.</summary>
public sealed record Remembered(string? MemoryId, string? Replaced = null, bool LearnedAgain = false, bool AlreadyKnown = false, string? Refused = null, int? Lifetime = null);

/// <summary>
/// Memory's commands (Agents; memory, slice 1): Remember, edit, forget, undo and bring back. Each decides against the layer as it is inside the
/// write, so two saves can't both take the last place in a full layer. Who may is checked by the caller (an agent's turn, Access for a person).
/// </summary>
public static class MemoryCommands
{
    /// <summary>The kept memories of a layer, with their days of use left; expired learned ones are left out unless asked for.</summary>
    public static List<(MemoryRow Memory, int? DaysLeft)> Layer(Func<string, object, IEnumerable<MemoryRow>> rows, Func<string, object, IEnumerable<string>> days,
        string layer, long ownerId, bool withExpired = false)
    {
        var used = days("SELECT day FROM memory_days WHERE layer=@layer AND owner_id=@ownerId", new { layer, ownerId }).ToList();
        return rows("SELECT * FROM memories WHERE layer=@layer AND owner_id=@ownerId AND state='kept' ORDER BY created_at", new { layer, ownerId })
            .Select(m => (m, MemoryRules.DaysLeft(m.Lifetime, m.Since, used)))
            .Where(x => withExpired || !MemoryRules.IsExpired(x.Item2)).ToList();
    }

    public static List<(MemoryRow Memory, int? DaysLeft)> Layer(IDecisionContext ctx, string layer, long ownerId, bool withExpired = false) =>
        Layer((sql, a) => ctx.Query<MemoryRow>(sql, a), (sql, a) => ctx.Query<string>(sql, a), layer, ownerId, withExpired);

    public static List<(MemoryRow Memory, int? DaysLeft)> Layer(SqliteConnection c, string layer, long ownerId, bool withExpired = false) =>
        Layer((sql, a) => c.Query<MemoryRow>(sql, a), (sql, a) => c.Query<string>(sql, a), layer, ownerId, withExpired);

    public static MemoryRow? Find(SqliteConnection c, string id) => c.QueryFirstOrDefault<MemoryRow>("SELECT * FROM memories WHERE id=@id", new { id });

    /// <summary>A layer's name as people read it: "Checkout app's memory" is the project's, "fixer's own memory" the agent's.</summary>
    public static string? OwnerName(Func<string, object, string?> scalar, string layer, long ownerId) => layer == MemoryRules.Project
        ? scalar("SELECT name FROM projects WHERE id=@ownerId", new { ownerId })
        : scalar("SELECT handle FROM members WHERE id=@ownerId AND kind='agent'", new { ownerId });

    /// <summary>
    /// Remember. Refuses a text that's empty, too long or looks like a secret, a memory to replace that isn't in the layer, and a full layer unless
    /// the save replaces one. The same text again is already known (nothing new). A lesson learned again after it expired comes back in the new
    /// words and lasts twice as long. MemorySaved, and MemoryReplaced for the memory it takes the place of.
    /// </summary>
    public static Remembered Remember(IEventStore store, Remember cmd)
    {
        var text = (cmd.Text ?? "").Trim();
        if (MemoryRules.Problem(text) is { } problem) return new(null, Refused: problem);
        var how = MemoryRules.CleanHow(cmd.How);
        if (how is not null && MemoryRules.LooksLikeASecret(how)) return new(null, Refused: "How it knows looks like a secret (a key, a token or a password), and secrets are never kept in memory. Nothing was saved.");
        Remembered outcome = new(null);
        store.Append(ctx =>
        {
            var name = OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), cmd.Layer, cmd.OwnerId) ?? "";
            var layerName = cmd.Layer == MemoryRules.Project ? $"{name}'s memory" : $"{name}'s own memory";
            var all = Layer(ctx, cmd.Layer, cmd.OwnerId, withExpired: true);
            var active = all.Where(m => !MemoryRules.IsExpired(m.DaysLeft)).ToList();
            MemoryRow? replaced = null;
            if (!string.IsNullOrWhiteSpace(cmd.Replaces))
            {
                replaced = all.Select(m => m.Memory).FirstOrDefault(m => m.Id == cmd.Replaces.Trim());
                if (replaced is null) { outcome = new(null, Refused: $"There's no memory {cmd.Replaces.Trim()} in {layerName}. Use an id from the memories you started with. Nothing was saved."); return []; }
            }
            if (replaced is null && active.Select(m => m.Memory).FirstOrDefault(m => string.Equals(m.Text, text, StringComparison.OrdinalIgnoreCase)) is { } same)
            { outcome = new(same.Id, AlreadyKnown: true); return []; }
            // the same lesson learned again after it expired: the failure came back, so it returns in the new words and lasts longer
            var relearned = replaced is null && cmd.Kind == MemoryRules.Learned
                ? all.Where(m => m.Memory.Kind == MemoryRules.Learned && MemoryRules.IsExpired(m.DaysLeft))
                    .Select(m => (m.Memory, Score: MemoryText.Similarity(m.Memory.Text, text))).Where(m => m.Score >= MemoryText.SameLesson)
                    .OrderByDescending(m => m.Score).Select(m => m.Memory).FirstOrDefault()
                : null;
            if (replaced is null && active.Count >= MemoryRules.Cap(cmd.Layer))
            {
                outcome = new(null, Refused: $"{layerName} is full ({MemoryRules.Cap(cmd.Layer)} memories). Save this with replaces set to the id of one it can take the place of, or forget one first. Nothing was saved.");
                return [];
            }
            int? lifetime = cmd.Kind != MemoryRules.Learned ? null
                : relearned is not null ? MemoryRules.Relearned(relearned.Lifetime)
                : replaced is { Kind: MemoryRules.Learned } ? replaced.Lifetime ?? MemoryRules.LearnedLifetime
                : MemoryRules.LearnedLifetime;
            var previous = replaced ?? relearned;
            var id = MemoryRules.NewId();
            long? postId = cmd.ThreadId is not null && cmd.ChannelId is not null ? ctx.NextId("posts") : null;
            var stream = MemoryRules.Stream(cmd.Layer, cmd.OwnerId);
            var events = new List<NewEvent>
            {
                new(stream, "MemorySaved", new
                {
                    memoryId = id, layer = cmd.Layer, ownerId = cmd.OwnerId, ownerName = name, kind = cmd.Kind, text, how, toldBy = cmd.ToldBy,
                    threadId = cmd.ThreadId, channelId = cmd.ChannelId, postId, lifetime, relearned = (previous?.Relearned ?? 0) + (relearned is null ? 0 : 1),
                    replaces = previous?.Id, learnedAgain = relearned is not null,
                }, cmd.SavedBy, cmd.Behalf, cmd.Turn),
            };
            if (previous is not null)
                events.Add(new(stream, "MemoryReplaced", new { memoryId = previous.Id, layer = cmd.Layer, ownerId = cmd.OwnerId, replacedBy = id, why = relearned is not null ? "learned again" : "replaced" },
                    cmd.SavedBy, cmd.Behalf, cmd.Turn));
            outcome = new(id, previous?.Id, relearned is not null, Lifetime: lifetime);
            return events;
        });
        return outcome;
    }

    /// <summary>Edit a kept memory's text. The same rules as a save: 400 characters, no secrets.</summary>
    public static string? Edit(IEventStore store, MemoryRow m, string text, long by)
    {
        text = (text ?? "").Trim();
        if (MemoryRules.Problem(text) is { } problem) return problem.Replace(" Nothing was saved.", "");
        if (m.State != "kept") return "That memory isn't kept any more.";
        store.Append([new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryEdited", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, text }, by)]);
        return null;
    }

    /// <summary>Forget a kept memory: no harness session starts with it again. Undo is <see cref="Restore"/>.</summary>
    public static string? Forget(IEventStore store, MemoryRow m, long by, long? behalf = null, string? turn = null)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        store.Append([new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryForgotten", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by, behalf, turn)]);
        return null;
    }

    /// <summary>Undo a save, from its card: the memory is forgotten, and the one it replaced (if any, and still waiting) is kept again.</summary>
    public static string? Undo(IEventStore store, MemoryRow m, long by)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        var stream = MemoryRules.Stream(m.Layer, m.OwnerId);
        store.Append(ctx =>
        {
            var events = new List<NewEvent> { new(stream, "MemoryForgotten", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, undo = true }, by) };
            foreach (var old in ctx.Query<string>("SELECT id FROM memories WHERE replaced_by=@id AND state='replaced'", new { id = m.Id }))
                events.Add(new(stream, "MemoryRestored", new { memoryId = old, layer = m.Layer, ownerId = m.OwnerId }, by));
            return events;
        });
        return null;
    }

    /// <summary>Bring back a forgotten memory (Undo of a forget), if the layer has room; whatever it had replaced is replaced again.</summary>
    public static string? Restore(IEventStore store, MemoryRow m, long by)
    {
        if (m.State == "kept") return null;
        if (m.State != "forgotten") return "That memory was replaced by another; edit that one instead.";
        string? refused = null;
        var stream = MemoryRules.Stream(m.Layer, m.OwnerId);
        store.Append(ctx =>
        {
            var events = new List<NewEvent>();
            var back = ctx.Query<string>("SELECT id FROM memories WHERE state='kept' AND id IN (SELECT json_extract(data,'$.replaces') FROM events WHERE stream_id=@stream AND type='MemorySaved' AND json_extract(data,'$.memoryId')=@id)",
                new { stream, id = m.Id }).ToList();
            if (back.Count == 0 && Layer(ctx, m.Layer, m.OwnerId).Count >= MemoryRules.Cap(m.Layer))
            { refused = $"That memory's layer is full ({MemoryRules.Cap(m.Layer)}): forget one first."; return []; }
            events.Add(new(stream, "MemoryRestored", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by));
            foreach (var old in back) events.Add(new(stream, "MemoryReplaced", new { memoryId = old, layer = m.Layer, ownerId = m.OwnerId, replacedBy = m.Id, why = "replaced" }, by));
            return events;
        });
        return refused;
    }

    /// <summary>What Remember says to an agent in a thread, or why nothing was saved there. The project's memory takes only what was learned in a
    /// channel every person in the project may see; a private channel's, a group message's and a direct message's memory come later, so a lesson
    /// from one of those is refused for now. Returns the project, or the reason.</summary>
    public static (long? ProjectId, string? Refused) WhereLearned(SqliteConnection c, long threadId, string agent)
    {
        var ch = c.QueryFirstOrDefault<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId });
        if (ch is null) return (null, "This thread isn't in a channel. Nothing was saved.");
        if (ch.Kind == "direct")
        {
            var people = c.ExecuteScalar<int>("SELECT COUNT(*) FROM channel_members cm JOIN members m ON m.id=cm.member_id WHERE cm.channel_id=@id AND m.kind='person'", new { id = ch.Id });
            return (null, people > 1
                ? $"This is a group message: what {agent} learns here may only be kept for the people in it, and CoWork doesn't keep a group message's memory yet. Nothing was saved."
                : $"This is a direct message: what {agent} learns here may only go to that person's own memory, and CoWork doesn't keep people's own memory yet. Nothing was saved.");
        }
        if (ch.IsPrivate)
            return (null, $"#{ch.Name} is a private channel: what {agent} learns here may only be kept for that channel, and CoWork doesn't keep a channel's own memory yet. Nothing was saved.");
        if (ch.ProjectId is not { } project)
            return (null, $"#{ch.Name} isn't in a project, so there's no project memory to keep this in. Nothing was saved.");
        if (!EveryoneInTheProjectSees(c, project, ch.Id))
            return (null, $"Not everyone in {Projects.Get(c, project)?.Name} may see #{ch.Name}, so its memory can't keep what was learned here. Nothing was saved.");
        return (project, null);
    }

    /// <summary>Whether every person who may see the project (its people and admins) may see the channel: what's learned there may then go to the
    /// project's memory, which they all see.</summary>
    public static bool EveryoneInTheProjectSees(SqliteConnection c, long projectId, long channelId)
    {
        var people = c.Query<long>(@"SELECT pe.member_id FROM people pe JOIN members m ON m.id=pe.member_id WHERE m.removed=0
            AND (pe.role='admin' OR pe.member_id IN (SELECT member_id FROM project_members WHERE project_id=@projectId))", new { projectId });
        return people.All(p => Access.CanSee(c, channelId, p));
    }
}
