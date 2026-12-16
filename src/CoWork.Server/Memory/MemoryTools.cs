using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// cowork_remember and cowork_forget (Agents; memory, slice 1): an agent keeps a lesson where it learned it, during its turn. Where is never
/// the agent's choice: a thread in a channel every person in the project may see keeps it in the project's memory, and every agent in the
/// project starts with it; anywhere else nothing is saved yet, and the agent is told why. The save shows in the thread as a card with Undo.
/// An agent's own memory is only what whoever answers for it told it, from the memory page.
/// </summary>
public static class MemoryTools
{
    public const string RememberTool = "cowork_remember", ForgetTool = "cowork_forget";

    public static JsonObject[] Definitions() =>
    [
        new()
        {
            ["name"] = RememberTool,
            ["description"] = "Remember a lesson for this project, so every agent in it starts its next threads knowing it. Save what a later thread couldn't easily " +
                "find out again and would act differently for knowing: how this project really behaves, traps, what people here want. Say what to do, not only what " +
                "went wrong. One fact in a sentence or two (400 characters at most), with dates written out. Don't save secrets, what the repository already records, " +
                "or details of this task. People in the thread see what you saved, with Undo. A lesson learned lasts 7 days of use, longer each time it's learned again; " +
                "what a person told you (\"from now on …\") lasts until someone forgets it.",
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["text"] = new JsonObject { ["type"] = "string", ["description"] = "The memory: one fact in a sentence or two." },
                    ["how"] = new JsonObject { ["type"] = "string", ["description"] = "How you know it holds, in a few words people can check: what you saw or checked (\"CI failed with duplicate migration 054 after #212 merged\"). Not its kind." },
                    ["kind"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("learned", "told"), ["description"] = "learned (you found it out; the default) or told (the person you're working for said it)." },
                    ["replaces"] = new JsonObject { ["type"] = "string", ["description"] = "The id of a memory this one corrects or takes the place of (mem-…), from the memories you started with." },
                },
                ["required"] = new JsonArray("text", "how"),
            },
        },
        new()
        {
            ["name"] = ForgetTool,
            ["description"] = "Forget a memory of this project that is wrong or out of date, by its id (mem-…). People in the project can bring it back.",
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
        long project; long channel; long? behalf; string? turn; string? projectName;
        using (var c = db.Open())
        {
            var (where, refused) = MemoryCommands.WhereLearned(c, who.ThreadId, who.Handle);
            if (refused is not null) return (refused, true, new { thread = who.ThreadId, saved = false });
            project = where!.Value;
            projectName = Projects.Get(c, project)?.Name;
            channel = c.ExecuteScalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = who.ThreadId });
            (turn, behalf) = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        }
        var kind = (string?)args["kind"] == MemoryRules.Told ? MemoryRules.Told : MemoryRules.Learned;
        if (kind == MemoryRules.Told && behalf is null)
            return ($"A told memory is what the person {who.Handle} works for said, and this turn isn't for anyone. Save it as learned. Nothing was saved.", true, new { saved = false });
        var how = (string?)args["how"];
        // a lesson says how the agent knows it, in words people can check ("learned" alone, say, tells them nothing)
        if (kind == MemoryRules.Learned && (how ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length < 3)
            return ("Say how you know it holds (how), in a few words: what you saw or checked, like \"#212 and #216 both added 054; CI passed after renumbering\". Nothing was saved.", true, new { saved = false });
        var r = MemoryCommands.Remember(store, new Remember(MemoryRules.Project, project, kind, (string?)args["text"] ?? "", how, who.AgentId,
            kind == MemoryRules.Told ? behalf : null, behalf, who.ThreadId, channel, (string?)args["replaces"], turn));
        if (r.Refused is { } why) return (why, true, new { saved = false });
        if (r.AlreadyKnown) return ($"{projectName}'s memory already says that ({r.MemoryId}). Nothing new was saved.", false, new { memoryId = r.MemoryId, alreadyKnown = true });
        var life = r.Lifetime is { } days ? $"It lasts {days} days of use{(r.LearnedAgain ? ", longer than before, since it was learned again" : "")}." : "It lasts until someone forgets it.";
        return ($"Remembered for {projectName} as {r.MemoryId}{(r.Replaced is { } old ? $", in place of {old}" : "")}. Every agent in {projectName} starts its next threads with it; " +
            $"people in this thread see it with Undo. {life}", false, new { memoryId = r.MemoryId, replaced = r.Replaced, learnedAgain = r.LearnedAgain });
    }

    public static (string, bool, object) Forget(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var id = ((string?)args["id"])?.Trim() ?? "";
        long? behalf; string? turn; MemoryRow? m; long? project;
        using (var c = db.Open())
        {
            var (where, _) = MemoryCommands.WhereLearned(c, who.ThreadId, who.Handle);
            project = where;
            m = MemoryCommands.Find(c, id);
            (turn, behalf) = c.QueryFirstOrDefault<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        }
        // only this project's memory, and only from a thread whose lessons it may keep: anything else is as if it weren't there
        if (m is null || m.State != "kept" || m.Layer != MemoryRules.Project || m.OwnerId != project)
            return ($"There's no memory {id} that {who.Handle} may forget here.", true, new { memoryId = id });
        MemoryCommands.Forget(store, m, who.AgentId, behalf, turn);
        return ($"Forgot {id}. No agent starts with it again; people in the project can bring it back.", false, new { memoryId = id });
    }
}
