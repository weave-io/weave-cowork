using System.Globalization;
using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// cowork_remind (Agents and Conversation; everyday conversation, slice 9): an agent sets a reminder for whoever gave it the work in this
/// thread (the person its turn runs for), and nobody else. The reminder is that person's (ReminderSet in person-{id}, set by the agent); they
/// see it in Later and in Activity when it's due, and may move or cancel it.
/// </summary>
public static class RemindTool
{
    public const string Name = "cowork_remind";

    public static JsonObject Definition() => new()
    {
        ["name"] = Name,
        ["description"] = "Set a reminder for the person who gave you this work: at the time you say, it comes back to them in CoWork with what to do. You can only remind them, nobody else. Use it when something can't be done now (\"merge once CI is green\").",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["when"] = new JsonObject { ["type"] = "string", ["description"] = "When, as an ISO 8601 date and time with its offset, like 2026-12-22T09:00:00+02:00." },
                ["what"] = new JsonObject { ["type"] = "string", ["description"] = "What to do then, in one short sentence." },
                ["person"] = new JsonObject { ["type"] = "string", ["description"] = "Who, as @handle. Default, and the only one allowed: whoever gave you this work." },
            },
            ["required"] = new JsonArray("when", "what"),
        },
    };

    public static (string, bool, object) Remind(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        using var c = db.Open();
        var behalf = c.ExecuteScalar<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        if (behalf is not { } personId || Q.Member(c, personId) is not { Kind: "person", Removed: false } person)
            return ($"{who.Handle} can set a reminder only while working for someone, and this turn isn't for anyone.", true, new { });
        var asked = ((string?)args["person"])?.Trim().TrimStart('@').ToLowerInvariant();
        if (!string.IsNullOrEmpty(asked) && asked != person.Handle.ToLowerInvariant())
            return ($"{who.Handle} can only remind whoever gave it this work, {person.DisplayName} (handle {person.Handle}), not {asked}.", true, new { person = person.Handle });
        var what = ((string?)args["what"])?.Trim() ?? "";
        if (what.Length == 0) return ("Say what to do then, in one short sentence.", true, new { });
        if (what.Length > 280) what = what[..280] + "…";
        var whenText = args["when"]?.ToString() ?? "";
        if (!DateTimeOffset.TryParse(whenText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when))
            return ($"\"{whenText}\" isn't a date and time. Give one like 2026-12-22T09:00:00+02:00.", true, new { });
        var dueAt = when.ToUnixTimeMilliseconds();
        if (dueAt <= Db.Now()) return ($"{when:u} has passed. Give a time ahead.", true, new { });
        if (dueAt > Db.Now() + Later.MostAheadMs) return ("That's too far ahead (a year at most).", true, new { });
        var root = Q.Post(c, who.ThreadId);
        if (root is null || !Access.CanSee(c, root.ChannelId, personId)) return ($"{person.DisplayName} can't see this thread, so {who.Handle} can't remind them of it.", true, new { });
        var reminderId = "rem-" + Guid.NewGuid().ToString("N")[..12];
        store.Append([new NewEvent($"person-{personId}", "ReminderSet", new { reminderId, personId, postId = root.Id, threadId = who.ThreadId, dueAt, note = what }, who.AgentId, personId)]);
        return ($"Reminder set for {person.DisplayName} at {when:u} (UTC): \"{what}\". It shows in their Later now and in their Activity when it's due; they can move or cancel it.",
            false, new { reminderId, person = person.Handle, dueAt });
    }
}
