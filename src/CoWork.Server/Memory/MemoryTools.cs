using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// cowork_remember and cowork_forget (Agents; memory, slices 1 to 3): an agent keeps a memory where it learned it, during its turn. Where is
/// never the agent's choice (<see cref="MemoryCommands.WhereToKeep"/>): a lesson from a channel every person in the project may see goes to the
/// project's memory; from a private channel, or a channel not everyone in the project may see, or a group message, to that channel's own memory;
/// what the person it works for told it ("from now on…") goes to their own memory, as does anything learned in their direct message (a side
/// conversation is one). A thread off the record keeps nothing new. A lesson about a person waits for them when they asked to be asked first. A project's save shows in the
/// thread as a card with Undo; a person's shows only to them, and nobody else learns it happened. An agent's own memory is only what whoever
/// answers for it told it, from the memory page.
/// </summary>
public static class MemoryTools
{
    public const string RememberTool = "cowork_remember", ForgetTool = "cowork_forget", RecallTool = "cowork_recall";

    /// <summary>Whether a tool call's title names a memory tool (OpenCode: "cowork_remember Rosa reads…"; Claude Code: "mcp__cowork__cowork_remember"):
    /// such a call is kept out of the thread's rows and the audit, since what it says, or even that it happened, may be one person's.</summary>
    public static bool Names(string? title) => title is not null && (title.Contains(RememberTool, StringComparison.Ordinal) || title.Contains(ForgetTool, StringComparison.Ordinal)
        || title.Contains(RecallTool, StringComparison.Ordinal));

    /// <summary>Whether a tool is one of memory's: kept out of the audit, like their rows.</summary>
    public static bool IsMemoryTool(string name) => name is RememberTool or ForgetTool or RecallTool;

    public static JsonObject[] Definitions() =>
    [
        new()
        {
            ["name"] = RememberTool,
            ["description"] = "Remember something so you, and other agents, start later threads knowing it. Save what a later thread couldn't easily find out again " +
                "and would act differently for knowing: how this project really behaves, traps, how people want to be worked with. Say what to do, not only what " +
                "went wrong. One fact in a sentence or two (400 characters at most), with dates written out. Don't save secrets, what the repository already records, " +
                "or details of this task. Where it's kept follows from where you are, not your choice: a lesson goes to this project's memory (people in the thread " +
                "see it, with Undo), or, in a private channel or a group message, to that channel's own memory, used only in its threads; in a channel outside any " +
                "project, it's suggested for the whole server's memory and waits for an admin; what the person you work " +
                "for told you (\"from now on …\") goes to their own memory, which only they see; in a direct message, everything goes to that person's own memory. " +
                "A thread off the record keeps nothing. A lesson learned lasts 7 days of use, longer each time it's learned again; a told one until it's forgotten.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] = "The memory: one fact in a sentence or two." },
                    ["how"] = new JsonObject { ["type"] = "string", ["description"] = "How you know it holds, in a few words people can check: what you saw or checked (\"CI failed with duplicate migration 054 after #212 merged\"). Not its kind." },
                    ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("learned", "told"), ["description"] = "learned (you found it out; the default) or told (the person you're working for said it)." },
                    ["for"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("person", "project"), ["description"] = "Only to override the default: project for something the person told you that is a rule for everyone in the project; person for a lesson about how the person you work for likes to work (it may wait for them to keep it)." },
                    ["replaces"] = new JsonObject { ["type"] = "string", ["description"] = "The id of a memory this one corrects or takes the place of (mem-…), from the memories you started with." },
                },
                ["required"] = new JsonArray("text", "how"),
            },
        },
        new()
        {
            ["name"] = RecallTool,
            ["description"] = "Read a memory you started with by title only (listed under \"More memories, over the budget\"), by its id (mem-…), when it matters to what you're doing. Only memories listed for this thread can be read.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["id"] = new JsonObject { ["type"] = "string", ["description"] = "The memory's id, like mem-3f2a9c01de." } },
                ["required"] = new JsonArray("id"),
            },
        },
        new()
        {
            ["name"] = ForgetTool,
            ["description"] = "Forget a memory that is wrong or out of date, by its id (mem-…): this project's, or the person you work for asked you to forget one of theirs. People in the project can bring a project's back; a person's is gone for good.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject { ["id"] = new JsonObject { ["type"] = "string", ["description"] = "The memory's id, like mem-3f2a9c01de." } },
                ["required"] = new JsonArray("id"),
            },
        },
    ];

    public static (string, bool, object) Remember(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var kind = (string?)args["kind"] == MemoryRules.Told ? MemoryRules.Told : MemoryRules.Learned;
        var forWhom = (string?)args["for"] is MemoryRules.Person or MemoryRules.Project ? (string?)args["for"] : null;
        MemoryCommands.Place where; long channel; long? behalf; string? turn; string? layerOwner; long[] sources = []; string learn = MemoryRules.Keep; bool sharedThread;
        using (var c = db.Open())
        {
            (turn, behalf) = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
            where = MemoryCommands.WhereToKeep(c, who.ThreadId, who.Handle, kind, forWhom, behalf);
            if (where.Refused is { } refused) return (refused, true, new { thread = who.ThreadId, saved = false });
            channel = c.ExecuteScalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = who.ThreadId });
            layerOwner = MemoryCommands.OwnerName((sql, a) => c.ExecuteScalar<string?>(sql, a), where.Layer!, where.OwnerId);
            sharedThread = !where.Direct;
            if (where.Layer == MemoryRules.Person)
            {
                sources = MemoryCommands.SourcesOf(c, who.ThreadId, who.AgentId);
                learn = MemoryCommands.Learn((sql, a) => c.ExecuteScalar<string?>(sql, a), where.OwnerId);
            }
        }
        if (kind == MemoryRules.Told && behalf is null)
            return ($"A told memory is what the person {who.Handle} works for said, and this turn isn't for anyone. Save it as learned. Nothing was saved.", true, new { saved = false });
        // in a direct message, a told memory is what its one person said, and nobody else's turn is taken there
        if (kind == MemoryRules.Told && where.Layer == MemoryRules.Person && behalf != where.OwnerId)
            return ($"A told memory is what {layerOwner} said, and this turn isn't for them. Save it as learned. Nothing was saved.", true, new { saved = false });
        var how = (string?)args["how"];
        // a lesson says how the agent knows it, in words people can check ("learned" alone, say, tells them nothing)
        if (kind == MemoryRules.Learned && (how ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length < 3)
            return ("Say how you know it holds (how), in a few words: what you saw or checked, like \"#212 and #216 both added 054; CI passed after renumbering\". Nothing was saved.", true, new { saved = false });
        if (where.Layer == MemoryRules.Person && kind == MemoryRules.Learned && learn == MemoryRules.Never)
            return ($"{layerOwner} asked agents not to keep what they learn about them. Nothing was saved.", true, new { saved = false });
        var r = MemoryCommands.Remember(store, new Remember(where.Layer!, where.OwnerId, kind, (string?)args["text"] ?? "", how, who.AgentId,
            kind == MemoryRules.Told ? behalf : null, behalf, who.ThreadId, channel, (string?)args["replaces"], turn)
        { Sources = sources, Suggest = where.Suggest || (kind == MemoryRules.Learned && learn == MemoryRules.Ask) });
        if (r.Refused is { } why) return (why, true, new { saved = false });
        var layerName = MemoryCommands.LayerName(where.Layer!, layerOwner ?? "");
        if (r.AlreadyKnown) return ($"{layerName} already says that ({r.MemoryId}). Nothing new was saved.", false, new { memoryId = r.MemoryId, alreadyKnown = true });
        var life = r.Lifetime is { } days ? $"It lasts {days} days of use{(r.LearnedAgain ? ", longer than before, since it was learned again" : "")}." : "It lasts until someone forgets it.";
        if (where.Layer == MemoryRules.Person)
        {
            // nobody else may learn that a person's memory was saved, so the agent is told not to say so where others read
            var quiet = sharedThread ? $" Others in this thread don't see that you saved it: don't mention it here." : "";
            if (r.Suggested)
                return ($"Suggested for {layerName} as {r.MemoryId}: {layerOwner} asked to be asked first, so it waits for them to keep it. Only they see it.{quiet}", false, new { memoryId = r.MemoryId, suggested = true });
            return ($"Remembered for {layerOwner} only, as {r.MemoryId}{(r.Replaced is { } was ? $", in place of {was}" : "")}: their own memory, which only they see. You start with it in threads only " +
                $"{layerOwner} is in, and in work they give you elsewhere only if they mark it fine in shared threads.{quiet} {life}", false, new { memoryId = r.MemoryId, replaced = r.Replaced });
        }
        if (r.Suggested && where.Layer == MemoryRules.Project)
            return ($"Suggested for {layerName} as {r.MemoryId}: {layerOwner}'s leads keep what agents learn, so it waits for one of them. Until then nobody starts with it.",
                false, new { memoryId = r.MemoryId, suggested = true });
        if (where.Layer == MemoryRules.Server)
        {
            // a public channel outside any project: everyone sees it, so the lesson may be everyone's, but Lumen Labs' memory is the admins' to keep
            return ($"Suggested for {layerName} as {r.MemoryId}: this channel isn't in a project, and what's learned here goes to {layerName}, which every agent " +
                $"starts with, so it waits for an admin to keep it. Until then nobody starts with it.", false, new { memoryId = r.MemoryId, suggested = true });
        }
        if (where.Layer == MemoryRules.Channel)
        {
            // kept where it was learned, never in the project: the agent says so in its words, as it would of any other save
            var because = layerOwner?.StartsWith('#') == true ? $"{layerOwner} is a private channel, or not everyone in its project may see it" : "this is a group message";
            return ($"Remembered for {layerName} as {r.MemoryId}{(r.Replaced is { } was ? $", in place of {was}" : "")}, not the project's: {because}, so it's kept here and only this " +
                $"channel's people see it. Agents start with it only in this channel's threads; people here see it with Undo. {life}", false, new { memoryId = r.MemoryId, replaced = r.Replaced, learnedAgain = r.LearnedAgain });
        }
        return ($"Remembered for {layerOwner} as {r.MemoryId}{(r.Replaced is { } old ? $", in place of {old}" : "")}. Every agent in {layerOwner} starts its next threads with it; " +
            $"people in this thread see it with Undo. {life}", false, new { memoryId = r.MemoryId, replaced = r.Replaced, learnedAgain = r.LearnedAgain });
    }

    /// <summary>cowork_recall: a memory's text, only if What a harness session starts with allows it for this agent in this thread now (for whoever
    /// gave this turn's work). Anything else reads as if it weren't there, so nobody can tell whether someone else's memory exists.</summary>
    public static (string, bool, object) Recall(Db db, Mcp.Caller who, JsonObject args)
    {
        var id = ((string?)args["id"])?.Trim() ?? "";
        using var c = db.Open();
        var behalf = c.QueryFirstOrDefault<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        var m = MemoryCommands.Find(c, id);
        if (m is null || m.State != "kept" || !StartsWith.Allows(new ReadContext(c), who.ThreadId, who.AgentId, behalf, id))
            return ($"There's no memory {id} that {who.Handle} may read here.", true, new { memoryId = id });
        var how = m.How is { } h ? $" How it's known: {h}" : "";
        return ($"{StartsWith.Line(m)}{how}", false, new { memoryId = id });
    }

    public static (string, bool, object) Forget(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var id = ((string?)args["id"])?.Trim() ?? "";
        long? behalf; string? turn; MemoryRow? m; (string Layer, long OwnerId)? shared;
        using (var c = db.Open())
        {
            (turn, behalf) = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
            var where = MemoryCommands.WhereToKeep(c, who.ThreadId, who.Handle, MemoryRules.Learned, MemoryRules.Project, behalf);
            shared = where.Layer is MemoryRules.Project or MemoryRules.Channel ? (where.Layer, where.OwnerId) : null;
            m = MemoryCommands.Find(c, id);
            // a project whose leads alone edit or forget its memory: an agent forgets one only in work a lead gave it
            if (m is { Layer: MemoryRules.Project } && MemoryPolicy.ForProject(c, m.OwnerId).Edit == MemoryPolicy.Leads && !(behalf is { } b && Access.CanEditProject(c, m.OwnerId, b)))
                shared = null;
        }
        // the memory this thread's lessons go to (the project's, or the channel's own), or a memory of the person this turn is for; anything else is
        // as if it weren't there, so nobody can tell whether someone else's memory exists
        var mayForget = m is { State: "kept" or "suggested" } && ((m.Layer, m.OwnerId) == shared || (m.Layer == MemoryRules.Person && m.OwnerId == behalf));
        if (!mayForget) return ($"There's no memory {id} that {who.Handle} may forget here.", true, new { memoryId = id });
        MemoryCommands.Forget(store, m!, who.AgentId, behalf, turn);
        return MemoryRules.KeptApart(m!.Layer)
            ? ($"Forgot {id}, for good: its text is deleted.", false, new { memoryId = id })
            : ($"Forgot {id}. No agent starts with it again; people in the project can bring it back.", false, new { memoryId = id });
    }
}
