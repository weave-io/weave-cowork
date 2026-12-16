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
    /// <summary>A person's memory marked "fine in shared threads".</summary>
    public bool Shared { get; set; }
    public string? ReplacedBy { get; set; }
    public long CreatedAt { get; set; }
}

/// <summary>Remember: what to keep, in which layer, by whom. The layer is decided before this (where it was learned, or the memory page's);
/// <paramref name="ThreadId"/> and <paramref name="ChannelId"/> are where it was learned, and an agent's save there gets a card.</summary>
public sealed record Remember(string Layer, long OwnerId, string Kind, string Text, string? How, long SavedBy, long? ToldBy, long? Behalf,
    long? ThreadId = null, long? ChannelId = null, string? Replaces = null, string? Turn = null)
{
    /// <summary>A person's memory: the channels it was learned from (<see cref="MemorySources"/>).</summary>
    public IReadOnlyList<long> Sources { get; init; } = [];
    /// <summary>A lesson about a person who asked to be asked first: it waits for them (MemorySuggested) instead of being kept.</summary>
    public bool Suggest { get; init; }
}

/// <summary>What came of Remember: the memory saved (or the one that already said it), the one it replaced, or why nothing was saved.</summary>
public sealed record Remembered(string? MemoryId, string? Replaced = null, bool LearnedAgain = false, bool AlreadyKnown = false, string? Refused = null, int? Lifetime = null, bool Suggested = false);

/// <summary>
/// Memory's commands (Agents; memory, slices 1 to 3): Remember, edit, forget, undo, bring back and move; for a person's own memory also keep (a
/// suggestion), mark fine in shared threads, forget everything, and their switch. Each decides against the layer as it is inside the write, so two
/// saves can't both take the last place in a full layer. Who may is checked by the caller (an agent's turn, Access for a person).
/// A person's memory and a channel's (<see cref="MemoryRules.KeptApart"/>) never put their text in an event: the text (and how the agent knows)
/// goes in memory_texts, in the same transaction, and the events keep ids only. Forget deletes that row, with SQLite's secure delete, so a
/// forgotten memory of theirs is gone and can't be brought back. A thread off the record saves nothing.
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

    /// <summary>A layer's owner as people read it: the project's name, the agent's handle, the person's display name.</summary>
    public static string? OwnerName(Func<string, object, string?> scalar, string layer, long ownerId) => layer switch
    {
        MemoryRules.Project => scalar("SELECT name FROM projects WHERE id=@ownerId", new { ownerId }),
        // a channel by its name; a group message by its people
        MemoryRules.Channel => scalar(@"SELECT CASE WHEN ch.kind='direct' THEN (SELECT group_concat(display_name, ', ') FROM (SELECT m.display_name FROM channel_members cm
            JOIN members m ON m.id=cm.member_id WHERE cm.channel_id=ch.id AND m.kind='person' AND m.removed=0 ORDER BY m.display_name)) ELSE '#' || ch.name END
            FROM channels ch WHERE ch.id=@ownerId", new { ownerId }),
        MemoryRules.Agent => scalar("SELECT handle FROM members WHERE id=@ownerId AND kind='agent'", new { ownerId }),
        MemoryRules.Person => scalar("SELECT display_name FROM members WHERE id=@ownerId AND kind='person'", new { ownerId }),
        _ => null,
    };

    /// <summary>"Checkout app's memory" is the project's; "#payments-incident's memory" a channel's, "the group message's memory (Rosa, Sam)" a
    /// group message's; "fixer's own memory" the agent's; "Rosa's own memory" the person's.</summary>
    public static string LayerName(string layer, string name) => layer switch
    {
        MemoryRules.Project => $"{name}'s memory",
        MemoryRules.Channel => name.StartsWith('#') ? $"{name}'s memory" : $"the group message's memory ({name})",
        _ => $"{name}'s own memory",
    };

    /// <summary>SQLite overwrites what it deletes, on this connection, so a forgotten text leaves nothing in the database file's free pages.</summary>
    static void SecureDelete(IDecisionContext ctx) => ctx.Execute("PRAGMA secure_delete=ON");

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
            // off the record: whoever started the thread, or a lead, turned memory off for it, so nothing new is kept from it
            if (cmd.ThreadId is { } thread && OffTheRecord.Who(ctx, thread) is { } who)
            {
                var whoName = ctx.Scalar<string?>("SELECT display_name FROM members WHERE id=@who", new { who }) ?? "Someone";
                outcome = new(null, Refused: $"This thread is off the record: {whoName} turned memory off for it, so nothing new is kept from it. You still start with what you knew. Nothing was saved.");
                return [];
            }
            var name = OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), cmd.Layer, cmd.OwnerId) ?? "";
            var layerName = LayerName(cmd.Layer, name);
            var personal = cmd.Layer == MemoryRules.Person;
            var apart = MemoryRules.KeptApart(cmd.Layer);
            var all = Layer(ctx, cmd.Layer, cmd.OwnerId, withExpired: true);
            // suggestions waiting for their person take a place too, so keeping one never overfills the layer
            var waiting = personal ? ctx.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@owner AND state='suggested'", new { layer = cmd.Layer, owner = cmd.OwnerId }).ToList() : [];
            var active = all.Where(m => !MemoryRules.IsExpired(m.DaysLeft)).ToList();
            MemoryRow? replaced = null;
            if (!string.IsNullOrWhiteSpace(cmd.Replaces))
            {
                replaced = all.Select(m => m.Memory).FirstOrDefault(m => m.Id == cmd.Replaces.Trim());
                if (replaced is null) { outcome = new(null, Refused: $"There's no memory {cmd.Replaces.Trim()} in {layerName}. Use an id from the memories you started with. Nothing was saved."); return []; }
            }
            if (replaced is null && active.Select(m => m.Memory).Concat(waiting).FirstOrDefault(m => string.Equals(m.Text, text, StringComparison.OrdinalIgnoreCase)) is { } same)
            { outcome = new(same.Id, AlreadyKnown: true); return []; }
            // the same lesson learned again after it expired: the failure came back, so it returns in the new words and lasts longer
            var relearned = replaced is null && cmd.Kind == MemoryRules.Learned
                ? all.Where(m => m.Memory.Kind == MemoryRules.Learned && MemoryRules.IsExpired(m.DaysLeft))
                    .Select(m => (m.Memory, Score: MemoryText.Similarity(m.Memory.Text, text))).Where(m => m.Score >= MemoryText.SameLesson)
                    .OrderByDescending(m => m.Score).Select(m => m.Memory).FirstOrDefault()
                : null;
            if (replaced is null && active.Count + waiting.Count >= MemoryRules.Cap(cmd.Layer))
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
            // a project's save gets a card in its thread, a post everyone there sees; a person's has none: only they see it, from their own view
            long? postId = !personal && cmd.ThreadId is not null && cmd.ChannelId is not null ? ctx.NextId("posts") : null;
            var stream = MemoryRules.Stream(cmd.Layer, cmd.OwnerId);
            var suggest = personal && cmd.Suggest && previous is null;
            if (apart)
                ctx.Execute("INSERT OR REPLACE INTO memory_texts(memory_id, person_id, channel_id, text, how) VALUES (@id,@person,@channel,@text,@how)",
                    new { id, person = personal ? cmd.OwnerId : (long?)null, channel = personal ? (long?)null : cmd.OwnerId, text, how });
            var events = new List<NewEvent>
            {
                new(stream, suggest ? "MemorySuggested" : "MemorySaved", new
                {
                    memoryId = id, layer = cmd.Layer, ownerId = cmd.OwnerId, ownerName = personal ? null : name, kind = cmd.Kind,
                    text = apart ? null : text, how = apart ? null : how, toldBy = cmd.ToldBy,
                    threadId = cmd.ThreadId, channelId = cmd.ChannelId, postId, lifetime, relearned = (previous?.Relearned ?? 0) + (relearned is null ? 0 : 1),
                    replaces = previous?.Id, learnedAgain = relearned is not null, sources = personal ? cmd.Sources.Distinct().ToArray() : null,
                }, cmd.SavedBy, cmd.Behalf, cmd.Turn),
            };
            if (suggest) { outcome = new(id, Lifetime: lifetime, Suggested: true); return events; }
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
        if (m.State is not ("kept" or "suggested")) return "That memory isn't kept any more.";
        var apart = MemoryRules.KeptApart(m.Layer);
        store.Append(ctx =>
        {
            if (apart) { SecureDelete(ctx); ctx.Execute("UPDATE memory_texts SET text=@text WHERE memory_id=@id", new { id = m.Id, text }); }
            return [new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryEdited", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, text = apart ? null : text }, by)];
        });
        return null;
    }

    /// <summary>Forget a kept memory: no harness session starts with it again. Undo is <see cref="Restore"/>.</summary>
    public static string? Forget(IEventStore store, MemoryRow m, long by, long? behalf = null, string? turn = null)
    {
        if (m.State is not ("kept" or "suggested")) return "That memory isn't kept any more.";
        store.Append(ctx =>
        {
            DeleteText(ctx, m);
            return [new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryForgotten", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by, behalf, turn)];
        });
        return null;
    }

    /// <summary>Undo a save, from its card: the memory is forgotten, and the one it replaced (if any, and still waiting) is kept again.</summary>
    public static string? Undo(IEventStore store, MemoryRow m, long by)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        var stream = MemoryRules.Stream(m.Layer, m.OwnerId);
        store.Append(ctx =>
        {
            DeleteText(ctx, m);
            var events = new List<NewEvent> { new(stream, "MemoryForgotten", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, undo = true }, by) };
            // each in its own layer's stream: a save that moved since leaves what it replaced where it was
            foreach (var old in ctx.Query<MemoryRow>("SELECT * FROM memories WHERE replaced_by=@id AND state='replaced'", new { id = m.Id }))
                events.Add(new(MemoryRules.Stream(old.Layer, old.OwnerId), "MemoryRestored", new { memoryId = old.Id, layer = old.Layer, ownerId = old.OwnerId }, by));
            return events;
        });
        return null;
    }

    /// <summary>Bring back a forgotten memory (Undo of a forget), if the layer has room; whatever it had replaced is replaced again.</summary>
    public static string? Restore(IEventStore store, MemoryRow m, long by)
    {
        if (m.State == "kept") return null;
        if (m.State != "forgotten") return "That memory was replaced by another; edit that one instead.";
        if (m.Layer == MemoryRules.Person) return "A memory of yours that was forgotten is gone for good: its text was deleted.";
        if (MemoryRules.KeptApart(m.Layer)) return "A channel's memory that was forgotten is gone for good: its text was deleted.";
        string? refused = null;
        var stream = MemoryRules.Stream(m.Layer, m.OwnerId);
        store.Append(ctx =>
        {
            var events = new List<NewEvent>();
            // what it replaced when it was saved: its MemorySaved is in the stream it was saved in, which isn't its own after a Move
            var back = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE state='kept' AND id IN (SELECT json_extract(data,'$.replaces') FROM events WHERE type='MemorySaved' AND json_extract(data,'$.memoryId')=@id)",
                new { id = m.Id }).ToList();
            if (back.Count == 0 && Layer(ctx, m.Layer, m.OwnerId).Count >= MemoryRules.Cap(m.Layer))
            { refused = $"That memory's layer is full ({MemoryRules.Cap(m.Layer)}): forget one first."; return []; }
            events.Add(new(stream, "MemoryRestored", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by));
            foreach (var old in back) events.Add(new(MemoryRules.Stream(old.Layer, old.OwnerId), "MemoryReplaced", new { memoryId = old.Id, layer = old.Layer, ownerId = old.OwnerId, replacedBy = m.Id, why = "replaced" }, by));
            return events;
        });
        return refused;
    }

    /// <summary>A person's or a channel's memory forgotten: its text deleted (secure delete), so nothing of what it said is left.</summary>
    static void DeleteText(IDecisionContext ctx, MemoryRow m)
    {
        if (!MemoryRules.KeptApart(m.Layer)) return;
        SecureDelete(ctx);
        ctx.Execute("DELETE FROM memory_texts WHERE memory_id=@id", new { id = m.Id });
    }

    /// <summary>Keep a lesson that waited for its person (Ask me first): MemoryKept. Refused when their memory is full.</summary>
    public static string? Keep(IEventStore store, MemoryRow m, long by)
    {
        if (m.State == "kept") return null;
        if (m.State != "suggested") return "That memory isn't waiting any more.";
        string? refused = null;
        store.Append(ctx =>
        {
            if (Layer(ctx, m.Layer, m.OwnerId).Count >= MemoryRules.Cap(m.Layer)) { refused = $"Your memory is full ({MemoryRules.Cap(m.Layer)}): forget one first."; return []; }
            return [new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryKept", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by)];
        });
        return refused;
    }

    /// <summary>Mark a person's memory fine in shared threads, or not: MemoryMarkedShared, MemoryUnmarkedShared.</summary>
    public static string? MarkShared(IEventStore store, MemoryRow m, bool shared, long by)
    {
        if (m.Layer != MemoryRules.Person) return "Only your own memories are marked for shared threads.";
        if (m.State is not ("kept" or "suggested")) return "That memory isn't kept any more.";
        if (m.Shared == shared) return null;
        store.Append([new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), shared ? "MemoryMarkedShared" : "MemoryUnmarkedShared", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId }, by)]);
        return null;
    }

    /// <summary>Forget everything about a person: every memory of theirs that isn't forgotten yet (kept, waiting or replaced) is forgotten, and
    /// every text of theirs deleted. By them (Forget everything about me), or by CoWork when they leave (<paramref name="by"/> null).</summary>
    public static int ForgetEverything(IEventStore store, long person, long? by)
    {
        var forgotten = 0;
        store.Append(ctx =>
        {
            var ids = ctx.Query<string>("SELECT id FROM memories WHERE layer=@layer AND owner_id=@person AND state<>'forgotten'", new { layer = MemoryRules.Person, person });
            SecureDelete(ctx);
            ctx.Execute("DELETE FROM memory_texts WHERE person_id=@person", new { person });
            forgotten = ids.Count;
            var stream = MemoryRules.Stream(MemoryRules.Person, person);
            return ids.Select(id => new NewEvent(stream, "MemoryForgotten", new { memoryId = id, layer = MemoryRules.Person, ownerId = person, everything = true }, by)).ToList();
        });
        return forgotten;
    }

    /// <summary>A person's switch "What agents learn about you": keep, ask (the default) or never. MemorySettingsChanged.</summary>
    public static string? SetLearn(IEventStore store, long person, string learn)
    {
        if (learn is not (MemoryRules.Keep or MemoryRules.Ask or MemoryRules.Never)) return "Choose keep, ask or never.";
        store.Append([new NewEvent(MemoryRules.Stream(MemoryRules.Person, person), "MemorySettingsChanged", new { layer = MemoryRules.Person, ownerId = person, personId = person, learn }, person)]);
        return null;
    }

    /// <summary>What a person said agents may do with what they learn about them: keep, ask (the default) or never.</summary>
    public static string Learn(Func<string, object, string?> scalar, long person) =>
        scalar("SELECT learn FROM memory_settings WHERE person_id=@person", new { person }) ?? MemoryRules.Ask;

    /// <summary>Where Remember keeps what an agent saves in a thread: a layer and its owner, or why nothing is saved there.
    /// <paramref name="Direct"/>: learned in a direct message, whose one person's own memory is the only place it may go.</summary>
    public sealed record Place(string? Layer, long OwnerId, string? Refused = null, bool Direct = false);

    /// <summary>
    /// Where an agent's save in a thread is kept. Never the agent's choice of layer, only of whom it is about:
    /// <list type="bullet">
    /// <item>In a direct message, the person's own memory, whatever was asked: direct messages stay direct. In a group message, the group
    /// message's own memory, whatever was asked: it is its people's, and never goes to a project.</item>
    /// <item>What the person the turn is for told it (<paramref name="kind"/> told), or anything about them (<paramref name="forWhom"/> "person"):
    /// their own memory (with the channel as a source, so it never goes where someone who can't see the channel can talk to the agent).</item>
    /// <item>Any other lesson, or a told memory for everyone (<paramref name="forWhom"/> "project"): the project's memory from a channel every
    /// person in the project may see; from a private channel, or one not everyone in its project may see, that channel's own memory. A public
    /// channel outside any project is refused for now.</item>
    /// </list>
    /// </summary>
    public static Place WhereToKeep(SqliteConnection c, long threadId, string agent, string kind, string? forWhom, long? behalf)
    {
        var ch = c.QueryFirstOrDefault<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId });
        if (ch is null) return new(null, 0, "This thread isn't in a channel. Nothing was saved.");
        if (ch.Kind == "direct")
        {
            var people = c.Query<long>("SELECT cm.member_id FROM channel_members cm JOIN members m ON m.id=cm.member_id WHERE cm.channel_id=@id AND m.kind='person' AND m.removed=0", new { id = ch.Id }).ToList();
            // a group message: what's learned there is its people's, so it stays with them
            if (people.Count > 1) return new(MemoryRules.Channel, ch.Id);
            return people.Count == 1 ? new(MemoryRules.Person, people[0], Direct: true) : new(null, 0, "Nobody is in this direct message any more. Nothing was saved.");
        }
        if (forWhom == MemoryRules.Person || (forWhom != MemoryRules.Project && kind == MemoryRules.Told))
            return behalf is { } person ? new(MemoryRules.Person, person)
                : new(null, 0, $"This turn isn't for anyone, so there's nobody's own memory to keep it in. Nothing was saved.");
        // where not everyone who sees the project's memory may look: the channel's own memory, which only its people see
        if (ch.IsPrivate || (ch.ProjectId is { } inProject && !EveryoneInTheProjectSees(c, inProject, ch.Id))) return new(MemoryRules.Channel, ch.Id);
        if (ch.ProjectId is not { } project)
            return new(null, 0, $"#{ch.Name} isn't in a project, so there's no project memory to keep this in. Nothing was saved.");
        return new(MemoryRules.Project, project);
    }

    /// <summary>
    /// Move: a memory to another layer, by a person. Only to a layer whose people may all see where the memory came from (the channel it was
    /// learned in, every channel it was learned from, or, for one told on the memory page, its own layer), so nothing learned in a private channel
    /// or a group message moves where someone who can't see it would read it: not into its project. This slice moves into a project's or a
    /// channel's memory. MemoryMoved, in the stream it leaves; its text follows the layer's rule (<see cref="MemoryRules.KeptApart"/>).
    /// </summary>
    public static string? Move(IEventStore store, MemoryRow m, string toLayer, long toOwner, long by)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        if (m.Layer == toLayer && m.OwnerId == toOwner) return null;
        string? refused = null;
        store.Append(ctx =>
        {
            if (MayMove(ctx, m, toLayer, toOwner) is { } why) { refused = why; return []; }
            if (Layer(ctx, toLayer, toOwner).Count >= MemoryRules.Cap(toLayer)) { refused = $"That memory is full ({MemoryRules.Cap(toLayer)}): forget one there first."; return []; }
            var name = OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), toLayer, toOwner) ?? "";
            var (fromApart, toApart) = (MemoryRules.KeptApart(m.Layer), MemoryRules.KeptApart(toLayer));
            if (toApart)
                ctx.Execute("INSERT OR REPLACE INTO memory_texts(memory_id, person_id, channel_id, text, how) VALUES (@id,@person,@channel,@text,@how)",
                    new { id = m.Id, person = toLayer == MemoryRules.Person ? toOwner : (long?)null, channel = toLayer == MemoryRules.Channel ? toOwner : (long?)null, text = m.Text, how = m.How });
            else if (fromApart) { SecureDelete(ctx); ctx.Execute("DELETE FROM memory_texts WHERE memory_id=@id", new { id = m.Id }); }
            return [new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryMoved", new
            {
                memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, toLayer, toOwnerId = toOwner, toOwnerName = toApart ? null : name,
                // a text kept apart enters the events only when it moves to a layer that keeps its texts there
                text = fromApart && !toApart ? m.Text : null, how = fromApart && !toApart ? m.How : null,
            }, by)];
        });
        return refused;
    }

    /// <summary>Why a memory may not move to a layer, or null when it may: everyone who may see that layer must see every place the memory came
    /// from. This slice moves into a project's or a channel's memory only.</summary>
    public static string? MayMove(IDecisionContext ctx, MemoryRow m, string toLayer, long toOwner)
    {
        if (toLayer is not (MemoryRules.Project or MemoryRules.Channel)) return "A memory moves into a project's or a channel's memory.";
        var audience = toLayer == MemoryRules.Project
            ? ctx.Query<long>(@"SELECT pe.member_id FROM people pe JOIN members m ON m.id=pe.member_id WHERE m.removed=0
                AND (pe.role='admin' OR pe.member_id IN (SELECT member_id FROM project_members WHERE project_id=@toOwner))", new { toOwner }).ToList()
            : ctx.Query<long>(@"SELECT px.member_id FROM people px JOIN members mx ON mx.id=px.member_id, channels ch
                WHERE ch.id=@toOwner AND mx.removed=0 AND " + Access.SeesChannel.Replace("@m", "px.member_id"), new { toOwner }).ToList();
        var name = OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), toLayer, toOwner) ?? "that memory";
        var where = toLayer == MemoryRules.Project ? name : name.StartsWith('#') ? name : "that group message";
        var channels = Sources(ctx, m);
        if ((channels.Count == 0 && m.Layer == MemoryRules.Project && !WhoCanTalk.AllSeeProject(ctx, audience, m.OwnerId))
            || channels.Any(ch => !WhoCanTalk.AllSeeChannel(ctx, audience, ch)))
            return $"Not everyone who sees {where}'s memory may see where this was learned, so it can't move there.";
        return null;
    }

    /// <summary>The channels a memory came from: the thread's it was learned in, every channel a person's was learned from, and for a channel's
    /// memory that channel itself.</summary>
    static List<long> Sources(IDecisionContext ctx, MemoryRow m)
    {
        var sources = ctx.Query<long>("SELECT channel_id FROM memory_sources WHERE memory_id=@id", new { id = m.Id }).ToHashSet();
        if (m.ChannelId is { } learnedIn) sources.Add(learnedIn);
        if (m.Layer == MemoryRules.Channel) sources.Add(m.OwnerId);
        return [.. sources];
    }

    /// <summary>
    /// The channels a person's memory saved in this thread was learned from: the thread's own (unless it's their direct message, which is theirs),
    /// the thread a side conversation is about, and every channel the agent read here (cowork_read_channel, cowork_search). A memory marked fine in
    /// shared threads is loaded only where everyone who can talk to the agent may see all of them, so what an agent read for one person in a
    /// channel others can't see never reaches those others through a memory.
    /// </summary>
    public static long[] SourcesOf(SqliteConnection c, long threadId, long agentId)
    {
        var sources = new HashSet<long>();
        var ch = c.QueryFirstOrDefault<ChannelRow>("SELECT ch.* FROM channels ch JOIN threads t ON t.channel_id=ch.id WHERE t.root_id=@threadId", new { threadId });
        if (ch is { Kind: not "direct" }) sources.Add(ch.Id);
        // a thread's channel is its root post's: a post nobody has replied to has no thread row yet, but it can still be read, or talked about
        long? ChannelOfThread(long? root) => root is { } r ? c.ExecuteScalar<long?>("SELECT channel_id FROM posts WHERE id=@r", new { r }) : null;
        long? ChannelNamed(string? name) => string.IsNullOrEmpty(name) ? null
            : c.ExecuteScalar<long?>("SELECT id FROM channels WHERE name=@name AND kind<>'direct'", new { name = name.TrimStart('#').ToLowerInvariant() });
        // a side conversation: the thread its first message is about
        if (ChannelOfThread(c.ExecuteScalar<long?>("SELECT json_extract(meta,'$.about.threadId') FROM posts WHERE id=@threadId", new { threadId })) is { } about) sources.Add(about);
        foreach (var data in c.Query<string>(@"SELECT data FROM events WHERE stream_id=@s AND type='CoworkToolCalled' AND json_extract(data,'$.agentId')=@agentId
            AND json_extract(data,'$.refused')=0 AND json_extract(data,'$.tool') IN ('cowork_read_channel','cowork_search')", new { s = $"thread-{threadId}", agentId }))
        {
            var detail = System.Text.Json.JsonDocument.Parse(data).RootElement.GetProperty("detail");
            if (detail.TryGetProperty("threadId", out var t) && t.ValueKind == JsonValueKind.Number && ChannelOfThread(t.GetInt64()) is { } read) sources.Add(read);
            if (detail.TryGetProperty("channel", out var n) && n.ValueKind == JsonValueKind.String && ChannelNamed(n.GetString()) is { } named) sources.Add(named);
            if (detail.TryGetProperty("channels", out var many) && many.ValueKind == JsonValueKind.Array)
                foreach (var x in many.EnumerateArray()) if (x.ValueKind == JsonValueKind.String && ChannelNamed(x.GetString()) is { } found) sources.Add(found);
        }
        return [.. sources.Order()];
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
