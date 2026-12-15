using System.Text.Json.Nodes;
using Dapper;

namespace CoWork.Server;

/// <summary>
/// cowork_draft_automation (Automations): an agent drafts an automation for the project of the thread it works in, when someone asks it for
/// work that should start by itself ("every Friday, write up the week"). It can't start itself: the draft does nothing until a lead turns it
/// on. Channels and agents are named as people say them (#general, scribe); who answers is whoever gave the agent this work, unless it names
/// someone else in the project.
/// </summary>
public static class DraftTool
{
    public const string Name = "cowork_draft_automation";

    static JsonObject S(string type, string description) => new() { ["type"] = type, ["description"] = description };

    public static JsonObject Definition() => new()
    {
        ["name"] = Name,
        ["description"] = "Draft an automation for this thread's project, when someone asks you for work that should start by itself: on a schedule (\"every Friday at 16:00\") " +
            "or whenever a post in a channel matches. You can't start yourself, so you draft it; it does nothing until a lead of the project turns it on. Steps run in order: " +
            "giveWork (an agent gets an instruction; its next step waits for that agent's answer), approval (asks whoever answers, who must say yes before it goes on), " +
            "post (posts in a channel: an earlier giveWork step's agent's answer, or fixed text).",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["name"] = S("string", "A short name, like Friday digest."),
                ["when"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "What starts it. A schedule: { kind: \"schedule\", days: [\"fri\"], at: \"16:00\", timeZone?: \"Europe/Amsterdam\", channel: \"#checkout-app\" (where its runs start a thread) }. " +
                        "A post: { kind: \"post\", channel: \"#deploys\", contains?: \"failed\", notAReply?: true }.",
                    ["properties"] = new JsonObject
                    {
                        ["kind"] = S("string", "schedule or post"), ["channel"] = S("string", "The channel, like #checkout-app."),
                        ["days"] = new JsonObject { ["type"] = "array", ["items"] = S("string", "sun, mon, tue, wed, thu, fri or sat"), ["description"] = "A schedule's days." },
                        ["at"] = S("string", "A schedule's time, 24-hour, like 16:00."), ["timeZone"] = S("string", "A schedule's IANA time zone; the server's when left out."),
                        ["contains"] = S("string", "A post's words to look for."), ["notAReply"] = S("boolean", "Only posts that start a conversation."),
                    },
                    ["required"] = new JsonArray("kind", "channel"),
                },
                ["steps"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "What it does, in order. { kind: \"giveWork\", agent: \"scribe\", instruction: \"…\" }, { kind: \"approval\", question: \"Post the digest in #general?\", yes?: \"Post it\", no?: \"Not this week\" }, " +
                        "{ kind: \"post\", channel: \"#general\", answerOf: 1 } (the answer of step 1's agent) or { kind: \"post\", channel: \"#general\", text: \"…\" }.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["kind"] = S("string", "giveWork, approval or post"), ["agent"] = S("string", "giveWork: the agent's handle."), ["instruction"] = S("string", "giveWork: what the agent should do."),
                            ["question"] = S("string", "approval: what it asks."), ["yes"] = S("string", "approval: the yes button's words."), ["no"] = S("string", "approval: the no button's words."),
                            ["channel"] = S("string", "post: where."), ["text"] = S("string", "post: fixed words."), ["answerOf"] = S("integer", "post: the number of the giveWork step whose answer it posts."),
                        },
                        ["required"] = new JsonArray("kind"),
                    },
                },
                ["whoAnswers"] = S("string", "Who answers its agents' asks and its approvals, as @handle. Default: whoever gave you this work."),
            },
            ["required"] = new JsonArray("name", "when", "steps"),
        },
    };

    static readonly string[] Days = ["sun", "mon", "tue", "wed", "thu", "fri", "sat"];

    public static (string, bool, object) Draft(Db db, Automations automations, Mcp.Caller who, JsonObject args)
    {
        AutomationBody body;
        long projectId, forPerson;
        using (var c = db.Open())
        {
            var root = Q.Post(c, who.ThreadId);
            var project = root is null ? null : Q.Channel(c, root.ChannelId)?.ProjectId;
            if (project is not { } p) return ("This thread isn't in a project, so there's nothing to draft an automation for. Automations belong to a project.", true, new { });
            projectId = p;
            var behalf = c.ExecuteScalar<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
            forPerson = behalf ?? 0;
            var whoAnswers = ((string?)args["whoAnswers"])?.Trim().TrimStart('@');
            if (!string.IsNullOrEmpty(whoAnswers))
            {
                var named = c.ExecuteScalar<long?>("SELECT id FROM members WHERE kind='person' AND removed=0 AND lower(handle)=lower(@whoAnswers)", new { whoAnswers });
                if (named is null) return ($"There's nobody called @{whoAnswers} here.", true, new { });
                forPerson = named.Value;
            }
            if (forPerson == 0) return ("Say who answers its asks and approvals (whoAnswers, as @handle): this turn isn't for anyone.", true, new { });
            long? ChannelId(string? name) => string.IsNullOrWhiteSpace(name) ? null : c.ExecuteScalar<long?>("SELECT id FROM channels WHERE name=@n AND kind='text'", new { n = name.Trim().TrimStart('#') });
            long? AgentId(string? handle) => string.IsNullOrWhiteSpace(handle) ? null : c.ExecuteScalar<long?>("SELECT id FROM members WHERE kind='agent' AND removed=0 AND lower(handle)=lower(@h)", new { h = handle.Trim().TrimStart('@') });
            if (args["when"] is not JsonObject when) return ("Say what starts it (when).", true, new { });
            var channelName = (string?)when["channel"];
            if (ChannelId(channelName) is not { } channel) return ($"There's no channel called {channelName ?? "(none)"}.", true, new { });
            int[]? days = null;
            if (when["days"] is JsonArray ds)
            {
                var list = new List<int>();
                foreach (var d in ds)
                {
                    var i = d?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)d : Array.IndexOf(Days, ((string?)d ?? "").Trim().ToLowerInvariant()[..Math.Min(3, ((string?)d ?? "").Trim().Length)]);
                    if (i is < 0 or > 6) return ($"{d} isn't a day: use sun, mon, tue, wed, thu, fri or sat.", true, new { });
                    list.Add(i);
                }
                days = list.ToArray();
            }
            var steps = new List<StepBody>();
            if (args["steps"] is not JsonArray ss || ss.Count == 0) return ("Say what it does (steps).", true, new { });
            foreach (var s in ss.OfType<JsonObject>())
            {
                var kind = (string?)s["kind"];
                long? agent = null, postIn = null;
                if (kind == "giveWork" && AgentId((string?)s["agent"]) is not { } a) return ($"There's no agent called {(string?)s["agent"] ?? "(none)"}.", true, new { });
                else if (kind == "giveWork") agent = AgentId((string?)s["agent"]);
                if (kind == "post" && ChannelId((string?)s["channel"]) is not { } pc) return ($"There's no channel called {(string?)s["channel"] ?? "(none)"} to post in.", true, new { });
                else if (kind == "post") postIn = ChannelId((string?)s["channel"]);
                steps.Add(new StepBody(kind, agent, (string?)s["instruction"], (string?)s["question"], (string?)s["yes"], (string?)s["no"], postIn, (string?)s["text"],
                    s["answerOf"] is JsonNode n && n.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)n : null));
            }
            body = new AutomationBody((string?)args["name"], new TriggerBody((string?)when["kind"], channel, new AuthorBody("anyone", null), (string?)when["contains"],
                    when["notAReply"] is JsonNode nr && nr.GetValueKind() == System.Text.Json.JsonValueKind.True, null, null, days, (string?)when["at"], (string?)when["timeZone"]),
                steps.ToArray(), new WhoAnswersBody("person", forPerson));
        }
        var done = automations.Draft(projectId, body, who.AgentId, who.ThreadId, forPerson);
        if (done.Refused is not null) return ($"The draft wasn't saved: {done.Refused}", true, new { });
        return ($"Drafted \"{body.Name}\". It does nothing until a lead of the project turns it on; a card in this thread lets them review it. Tell the person what you drafted and that a lead turns it on.",
            false, new { automationId = done.Id });
    }
}
