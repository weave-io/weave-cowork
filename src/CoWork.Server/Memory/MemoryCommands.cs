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
    /// <summary>A suggestion: the memories it takes the place of once it's kept (JSON array of ids), such as the two project memories a lesson
    /// learned in two projects was suggested for Lumen Labs from.</summary>
    public string? TakesPlaceOf { get; set; }
    public long CreatedAt { get; set; }

    public string[] TakesThePlaceOf() => TakesPlaceOf is { } j ? JsonSerializer.Deserialize<string[]>(j) ?? [] : [];
}

/// <summary>Remember: what to keep, in which layer, by whom. The layer is decided before this (where it was learned, or the memory page's);
/// <paramref name="ThreadId"/> and <paramref name="ChannelId"/> are where it was learned, and an agent's save there gets a card.</summary>
public sealed record Remember(string Layer, long OwnerId, string Kind, string Text, string? How, long SavedBy, long? ToldBy, long? Behalf,
    long? ThreadId = null, long? ChannelId = null, string? Replaces = null, string? Turn = null)
{
    /// <summary>A person's memory: the channels it was learned from (<see cref="MemorySources"/>).</summary>
    public IReadOnlyList<long> Sources { get; init; } = [];
    /// <summary>It waits (MemorySuggested) instead of being kept: a lesson about a person who asked to be asked first waits for them; one for
    /// Lumen Labs' memory waits for an admin.</summary>
    public bool Suggest { get; init; }
}

/// <summary>What came of Remember: the memory saved (or the one that already said it), the one it replaced, or why nothing was saved.</summary>
public sealed record Remembered(string? MemoryId, string? Replaced = null, bool LearnedAgain = false, bool AlreadyKnown = false, string? Refused = null, int? Lifetime = null, bool Suggested = false);

/// <summary>
/// Memory's commands (Agents; memory, slices 1 to 4): Remember, edit, forget, undo, bring back, move and keep (a suggestion); suggest for Lumen
/// Labs (a person's, or the automation's for a lesson learned in two projects); for a person's own memory also mark fine in shared threads, forget
/// everything, and their switch. Each decides against the layer as it is inside the write, so two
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
        // how long a learned memory lasts is the server's knob: as saved (doubling), 28 days of use, or until forgotten
        var lifetime = days("SELECT lifetime FROM memory_server_settings WHERE id=0", new { }).FirstOrDefault() ?? MemoryPolicy.Doubling;
        return rows("SELECT * FROM memories WHERE layer=@layer AND owner_id=@ownerId AND state='kept' ORDER BY created_at", new { layer, ownerId })
            .Select(m => { m.Lifetime = MemoryPolicy.Lifetime(lifetime, m.Kind, m.Lifetime); return (m, MemoryRules.DaysLeft(m.Lifetime, m.Since, used)); })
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
        MemoryRules.Server => scalar("SELECT value FROM settings WHERE key='server_name'", new { }) ?? "This server",
        MemoryRules.Project => scalar("SELECT name FROM projects WHERE id=@ownerId", new { ownerId }),
        // a channel by its name; a group message by its people
        MemoryRules.Channel => scalar(@"SELECT CASE WHEN ch.kind='direct' THEN (SELECT group_concat(display_name, ', ') FROM (SELECT m.display_name FROM channel_members cm
            JOIN members m ON m.id=cm.member_id WHERE cm.channel_id=ch.id AND m.kind='person' AND m.removed=0 ORDER BY m.display_name)) ELSE '#' || ch.name END
            FROM channels ch WHERE ch.id=@ownerId", new { ownerId }),
        MemoryRules.Agent => scalar("SELECT handle FROM members WHERE id=@ownerId AND kind='agent'", new { ownerId }),
        MemoryRules.Person => scalar("SELECT display_name FROM members WHERE id=@ownerId AND kind='person'", new { ownerId }),
        _ => null,
    };

    /// <summary>"Lumen Labs' memory" is the server's; "Checkout app's memory" a project's; "#payments-incident's memory" a channel's, "the group
    /// message's memory (Rosa, Sam)" a group message's; "fixer's own memory" the agent's; "Rosa's own memory" the person's.</summary>
    public static string LayerName(string layer, string name) => layer switch
    {
        MemoryRules.Server or MemoryRules.Project => $"{ProjectTools.Possessive(name)} memory",
        MemoryRules.Channel => name.StartsWith('#') ? $"{ProjectTools.Possessive(name)} memory" : $"the group message's memory ({name})",
        _ => $"{name}'s own memory",
    };

    /// <summary>Whether this memory's text is kept out of the events (in memory_texts): every memory of a layer that keeps its texts apart, and a
    /// suggestion for Lumen Labs made from a person's own memory, until an admin keeps it.</summary>
    static bool TextApart(IDecisionContext ctx, MemoryRow m) =>
        MemoryRules.KeptApart(m.Layer) || ctx.Scalar<int>("SELECT COUNT(*) FROM memory_texts WHERE memory_id=@id", new { id = m.Id }) > 0;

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
            // the knobs: the server's (paused, off, the layer off), the agent's (may it save?) and the project's (agents' memories now, as
            // suggestions a lead keeps, or not saved)
            if (MemoryPolicy.NotSaved(MemoryPolicy.ForServer(ctx), cmd.Layer, layerName) is { } notSaved) { outcome = new(null, Refused: notSaved); return []; }
            var suggestHere = cmd.Suggest;
            if (ctx.Scalar<string?>("SELECT handle FROM members WHERE id=@id AND kind='agent'", new { id = cmd.SavedBy }) is { } agentHandle)
            {
                if (!MemoryPolicy.ForAgent(ctx, cmd.SavedBy).MaySave)
                { outcome = new(null, Refused: $"Whoever answers for {agentHandle} turned off its saving what it learns. Nothing was saved."); return []; }
                if (cmd.Layer == MemoryRules.Project)
                {
                    var saves = MemoryPolicy.ForProject(ctx, cmd.OwnerId).Saves;
                    if (saves == MemoryPolicy.SaveOff) { outcome = new(null, Refused: $"{name}'s leads turned agents' memories off. Nothing was saved."); return []; }
                    if (saves == MemoryPolicy.SaveSuggest) suggestHere = true;
                }
            }
            var personal = cmd.Layer == MemoryRules.Person;
            var apart = MemoryRules.KeptApart(cmd.Layer);
            var all = Layer(ctx, cmd.Layer, cmd.OwnerId, withExpired: true);
            var waiting = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@layer AND owner_id=@owner AND state='suggested'", new { layer = cmd.Layer, owner = cmd.OwnerId }).ToList();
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
            // what waits for an admin (Lumen Labs) replaces nothing until it's kept, whatever it names
            var suggest = suggestHere && (replaced is null && relearned is null || !personal);
            // suggestions waiting for their person take a place too, so keeping one never overfills the layer; elsewhere what waits is capped apart
            if (suggest && !personal && waiting.Count >= MemoryRules.Cap(cmd.Layer))
            {
                outcome = new(null, Refused: $"{layerName} has {waiting.Count} suggestions waiting already: it takes no more until someone keeps or drops one. Nothing was saved.");
                return [];
            }
            if (!(suggest && !personal) && replaced is null && active.Count + (personal ? waiting.Count : 0) >= MemoryRules.Cap(cmd.Layer))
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
            // a project's save gets a card in its thread, a post everyone there sees; a person's has none: only they see it, from their own view;
            // nor has a suggestion for Lumen Labs, which only admins see until one of them keeps it
            long? postId = !personal && !suggest && cmd.ThreadId is not null && cmd.ChannelId is not null ? ctx.NextId("posts") : null;
            var stream = MemoryRules.Stream(cmd.Layer, cmd.OwnerId);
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
                    replaces = suggest ? null : previous?.Id, learnedAgain = relearned is not null, sources = personal ? cmd.Sources.Distinct().ToArray() : null,
                    takesThePlaceOf = suggest && previous is not null ? new[] { previous.Id } : null,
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
        store.Append(ctx =>
        {
            var apart = TextApart(ctx, m);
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
            var deleted = DeleteText(ctx, m);
            return [new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryForgotten", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, textDeleted = deleted ? true : (bool?)null }, by, behalf, turn)];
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
        if (m.Text.Length == 0) return "That memory was forgotten for good: its text was deleted.";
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

    /// <summary>A memory whose text is kept apart forgotten: its text deleted (secure delete), so nothing of what it said is left. Whether it had one.</summary>
    static bool DeleteText(IDecisionContext ctx, MemoryRow m)
    {
        if (!TextApart(ctx, m)) return false;
        SecureDelete(ctx);
        ctx.Execute("DELETE FROM memory_texts WHERE memory_id=@id", new { id = m.Id });
        return true;
    }

    /// <summary>
    /// Keep a memory that waited (MemoryKept): a lesson about a person who asked to be asked first, by them; a suggestion for Lumen Labs, by an
    /// admin; a project's agents' lesson where its leads keep them. Refused when the layer is full. A suggestion that takes the place of others
    /// (the project memories a lesson learned in two projects came from, the person's own memory it was suggested from) replaces each that is
    /// still kept. A text kept apart only while it waited (a person's, suggested for Lumen Labs) goes into the event: it's everyone's now.
    /// </summary>
    public static string? Keep(IEventStore store, MemoryRow m, long by)
    {
        if (m.State == "kept") return null;
        if (m.State != "suggested") return "That memory isn't waiting any more.";
        string? refused = null;
        store.Append(ctx =>
        {
            if (Layer(ctx, m.Layer, m.OwnerId).Count >= MemoryRules.Cap(m.Layer))
            {
                var name = LayerName(m.Layer, OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), m.Layer, m.OwnerId) ?? "");
                refused = m.Layer == MemoryRules.Person ? $"Your memory is full ({MemoryRules.Cap(m.Layer)}): forget one first." : $"{name} is full ({MemoryRules.Cap(m.Layer)}): forget one first.";
                return [];
            }
            string? text = null, how = null;
            if (!MemoryRules.KeptApart(m.Layer) && TextApart(ctx, m))
            {
                (text, how) = ctx.Query<(string Text, string? How)>("SELECT text, how FROM memory_texts WHERE memory_id=@id", new { id = m.Id }).First();
                SecureDelete(ctx);
                ctx.Execute("DELETE FROM memory_texts WHERE memory_id=@id", new { id = m.Id });
            }
            var events = new List<NewEvent> { new(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryKept", new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, text, how }, by) };
            var list = m.TakesThePlaceOf();
            foreach (var old in ctx.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @list AND state='kept'", new { list }))
                events.Add(new(MemoryRules.Stream(old.Layer, old.OwnerId), "MemoryReplaced", new { memoryId = old.Id, layer = old.Layer, ownerId = old.OwnerId, replacedBy = m.Id, why = "kept in its place" }, by));
            return events;
        });
        return refused;
    }

    /// <summary>
    /// Suggest for Lumen Labs (SuggestServerMemory), by a person who isn't an admin: a memory they may change (their own, a project's) waits for
    /// an admin in memory-server (MemorySuggested), and once kept it takes the place of the one it came from. The rule is Move's: whoever sees the
    /// suggestion (the admins) must see every place it came from, and a channel's memory never goes. A person's text stays out of the events,
    /// kept apart as theirs (forgetting everything about them deletes it), until an admin keeps it.
    /// </summary>
    public static string? SuggestForServer(IEventStore store, MemoryRow m, long by)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        if (m.Layer == MemoryRules.Server) return null;
        string? refused = null;
        store.Append(ctx =>
        {
            if (MemoryPolicy.NotSaved(MemoryPolicy.ForServer(ctx), MemoryRules.Server, LayerName(MemoryRules.Server, OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), MemoryRules.Server, 0) ?? ""))
                is { } off) { refused = off.Replace(" Nothing was saved.", ""); return []; }
            if (MayMove(ctx, m, MemoryRules.Server, 0) is { } why) { refused = why; return []; }
            var waiting = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@server AND state IN ('kept','suggested')", new { server = MemoryRules.Server }).ToList();
            if (waiting.Any(x => x.State == "suggested" && x.TakesThePlaceOf().Contains(m.Id))) { refused = "It's waiting for an admin already."; return []; }
            if (waiting.Any(x => string.Equals(x.Text, m.Text, StringComparison.OrdinalIgnoreCase))) { refused = "Lumen Labs' memory already says that."; return []; }
            if (waiting.Count(x => x.State == "suggested") >= MemoryRules.ServerCap) { refused = $"{MemoryRules.ServerCap} suggestions are waiting for an admin already: try again once they've kept or dropped some."; return []; }
            var id = MemoryRules.NewId();
            var apart = MemoryRules.KeptApart(m.Layer);
            if (apart)
                ctx.Execute("INSERT INTO memory_texts(memory_id, person_id, channel_id, text, how) VALUES (@id,@person,NULL,@text,@how)",
                    new { id, person = m.Layer == MemoryRules.Person ? m.OwnerId : (long?)null, text = m.Text, how = m.How });
            return [new NewEvent(MemoryRules.Stream(MemoryRules.Server, 0), "MemorySuggested", new
            {
                memoryId = id, layer = MemoryRules.Server, ownerId = 0L, kind = m.Kind, text = apart ? null : m.Text, how = apart ? null : m.How, toldBy = m.ToldBy,
                lifetime = m.Lifetime, relearned = m.Relearned, takesThePlaceOf = new[] { m.Id }, fromLayer = m.Layer,
            }, by)];
        });
        return refused;
    }

    /// <summary>
    /// Suggest for Lumen Labs, by the automation "a lesson learned in two projects" (<see cref="SuggestForLumenLabs"/>): two kept project memories
    /// in different projects that say the same lesson (<see cref="MemoryText"/>), neither suggested before and not already in Lumen Labs' memory,
    /// wait for the admins as one (MemorySuggested in memory-server, by CoWork). It says what the newer one says; learned in two places, it lasts
    /// as long as a lesson learned again. Kept (Make it Lumen Labs'), it replaces both. Admins may see every project's memory, so nothing reaches
    /// them that they couldn't read; once kept, everyone sees it, which is the admin's call. Whether one was suggested.
    /// </summary>
    public static bool SuggestLearnedInTwoProjects(IEventStore store, string first, string second)
    {
        var suggested = false;
        store.Append(ctx =>
        {
            suggested = false;
            if (!MemoryPolicy.ForServer(ctx).InUse(MemoryRules.Server)) return [];
            var pair = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE id IN @ids AND layer=@project AND state='kept'", new { ids = new[] { first, second }, project = MemoryRules.Project }).ToList();
            if (pair.Count != 2 || pair[0].OwnerId == pair[1].OwnerId || MemoryText.Similarity(pair[0].Text, pair[1].Text) < MemoryText.SameLesson) return [];
            var server = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@server", new { server = MemoryRules.Server }).ToList();
            if (server.Any(x => x.TakesThePlaceOf().Intersect([first, second]).Any())) return [];
            if (server.Any(x => x.State is "kept" or "suggested" && pair.Any(p => MemoryText.Similarity(x.Text, p.Text) >= MemoryText.SameLesson))) return [];
            if (server.Count(x => x.State == "suggested") >= MemoryRules.ServerCap) return [];
            var newer = pair.OrderByDescending(p => p.Since).ThenByDescending(p => p.CreatedAt).First();
            var learned = pair.Any(p => p.Kind == MemoryRules.Learned);
            var names = pair.Select(p => OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), MemoryRules.Project, p.OwnerId) ?? "a project").OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            suggested = true;
            return [new NewEvent(MemoryRules.Stream(MemoryRules.Server, 0), "MemorySuggested", new
            {
                memoryId = MemoryRules.NewId(), layer = MemoryRules.Server, ownerId = 0L, kind = learned ? MemoryRules.Learned : MemoryRules.Told, text = newer.Text,
                how = $"Learned in {names[0]} and in {names[1]}.", toldBy = learned ? null : newer.ToldBy,
                lifetime = learned ? MemoryRules.Relearned(pair.Max(p => p.Lifetime)) : (int?)null, relearned = pair.Max(p => p.Relearned) + 1,
                takesThePlaceOf = pair.OrderBy(p => p.CreatedAt).Select(p => p.Id).ToArray(), learnedInTwoProjects = true,
            }, null)];
        });
        return suggested;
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
            // and what they suggested for Lumen Labs from their own memory that still waits: its text is theirs until an admin keeps it
            var suggested = ctx.Query<string>(@"SELECT m.id FROM memories m JOIN memory_texts t ON t.memory_id=m.id WHERE t.person_id=@person AND m.layer=@server AND m.state='suggested'",
                new { person, server = MemoryRules.Server }).ToList();
            SecureDelete(ctx);
            ctx.Execute("DELETE FROM memory_texts WHERE person_id=@person", new { person });
            forgotten = ids.Count + suggested.Count;
            var stream = MemoryRules.Stream(MemoryRules.Person, person);
            return ids.Select(id => new NewEvent(stream, "MemoryForgotten", new { memoryId = id, layer = MemoryRules.Person, ownerId = person, everything = true }, by))
                .Concat(suggested.Select(id => new NewEvent(MemoryRules.Stream(MemoryRules.Server, 0), "MemoryForgotten", new { memoryId = id, layer = MemoryRules.Server, ownerId = 0L, textDeleted = true }, by)))
                .ToList();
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
    /// <paramref name="Direct"/>: learned in a direct message, whose one person's own memory is the only place it may go.
    /// <paramref name="Suggest"/>: it waits for an admin (Lumen Labs' memory is theirs to keep).</summary>
    public sealed record Place(string? Layer, long OwnerId, string? Refused = null, bool Direct = false, bool Suggest = false);

    /// <summary>
    /// Where an agent's save in a thread is kept. Never the agent's choice of layer, only of whom it is about:
    /// <list type="bullet">
    /// <item>In a direct message, the person's own memory, whatever was asked: direct messages stay direct. In a group message, the group
    /// message's own memory, whatever was asked: it is its people's, and never goes to a project.</item>
    /// <item>What the person the turn is for told it (<paramref name="kind"/> told), or anything about them (<paramref name="forWhom"/> "person"):
    /// their own memory (with the channel as a source, so it never goes where someone who can't see the channel can talk to the agent).</item>
    /// <item>Any other lesson, or a told memory for everyone (<paramref name="forWhom"/> "project"): the project's memory from a channel every
    /// person in the project may see; from a private channel, or one not everyone in its project may see, that channel's own memory; from a public
    /// channel outside any project (which everyone sees), a suggestion for Lumen Labs' memory, which waits for an admin.</item>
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
        if (ch.ProjectId is not { } project) return new(MemoryRules.Server, 0, Suggest: true);
        return new(MemoryRules.Project, project);
    }

    /// <summary>
    /// Move: a memory to another layer, by a person. Only to a layer whose people may all see where the memory came from (the channel it was
    /// learned in, every channel it was learned from, or, for one told on the memory page, its own layer), so nothing learned in a private channel
    /// or a group message moves where someone who can't see it would read it: not into its project. It moves into Lumen Labs' memory (by an admin;
    /// anyone else suggests it, <see cref="SuggestForServer"/>), a project's, a channel's or a person's own. MemoryMoved, in the stream it leaves;
    /// its text follows the layer's rule (<see cref="MemoryRules.KeptApart"/>): into the events when it leaves a person's or a channel's memory for
    /// one that keeps its texts there, out of them (into memory_texts) the other way.
    /// </summary>
    public static string? Move(IEventStore store, MemoryRow m, string toLayer, long toOwner, long by)
    {
        if (m.State != "kept") return "That memory isn't kept any more.";
        if (m.Layer == toLayer && m.OwnerId == toOwner) return null;
        string? refused = null;
        store.Append(ctx =>
        {
            var toName = LayerName(toLayer, OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), toLayer, toOwner) ?? "");
            if (MemoryPolicy.NotSaved(MemoryPolicy.ForServer(ctx), toLayer, toName) is { } off) { refused = off.Replace(" Nothing was saved.", ""); return []; }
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
    /// from. For Lumen Labs' memory that's its admins, who keep what goes in (an admin moves it, or keeps what someone else suggested): what
    /// everyone sees once it's kept is the admin's call, as when they add one. A private channel's or a group message's memory never goes there.</summary>
    public static string? MayMove(IDecisionContext ctx, MemoryRow m, string toLayer, long toOwner)
    {
        if (toLayer is not (MemoryRules.Server or MemoryRules.Project or MemoryRules.Channel or MemoryRules.Person))
            return "A memory moves into Lumen Labs', a project's, a channel's or a person's own memory.";
        if (toLayer == MemoryRules.Server && m.Layer == MemoryRules.Channel)
            return "What was learned in a private channel or a group message stays with its people, so it can't go to Lumen Labs' memory.";
        var audience = toLayer switch
        {
            MemoryRules.Server => ctx.Query<long>("SELECT pe.member_id FROM people pe JOIN members m ON m.id=pe.member_id WHERE m.removed=0 AND pe.role='admin'").ToList(),
            MemoryRules.Person => [toOwner],
            MemoryRules.Project => ctx.Query<long>(@"SELECT pe.member_id FROM people pe JOIN members m ON m.id=pe.member_id WHERE m.removed=0
                AND (pe.role='admin' OR pe.member_id IN (SELECT member_id FROM project_members WHERE project_id=@toOwner))", new { toOwner }).ToList(),
            _ => ctx.Query<long>(@"SELECT px.member_id FROM people px JOIN members mx ON mx.id=px.member_id, channels ch
                WHERE ch.id=@toOwner AND mx.removed=0 AND " + Access.SeesChannel.Replace("@m", "px.member_id"), new { toOwner }).ToList(),
        };
        var name = OwnerName((sql, a) => ctx.Scalar<string?>(sql, a), toLayer, toOwner) ?? "that memory";
        var where = toLayer switch
        {
            MemoryRules.Server or MemoryRules.Project => name,
            MemoryRules.Person => $"{name}'s own",
            _ => name.StartsWith('#') ? name : "that group message",
        };
        var channels = Sources(ctx, m);
        if ((channels.Count == 0 && m.Layer == MemoryRules.Project && !WhoCanTalk.AllSeeProject(ctx, audience, m.OwnerId))
            || channels.Any(ch => !WhoCanTalk.AllSeeChannel(ctx, audience, ch)))
            return $"Not everyone who sees {(where.EndsWith("'s own") ? where : ProjectTools.Possessive(where))} memory may see where this was learned, so it can't move there.";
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
