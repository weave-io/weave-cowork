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
        ["description"] = "Draft an automation for this thread's project, when someone asks you for work that should start by itself: on a schedule (\"every Friday at 16:00\"), " +
            "whenever a post in a channel matches, a reaction, a resolved thread, an ask left waiting, someone joining the project, a form filled in, or a webhook's delivery. You can't start yourself, so you draft it; it does nothing until a lead of the project turns it on. Steps run in order: " +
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
                        "A post: { kind: \"post\", channel: \"#deploys\", contains?: \"failed\", notAReply?: true }. " +
                        "A reaction: { kind: \"reaction\", emoji: \"🐛\", channel?: \"#checkout-app\" } (not 👀 ✅ 🛑, which are signals). " +
                        "A resolved thread: { kind: \"resolved\", channel?: \"#checkout-app\", resolvedBy?: \"fixer\" }. " +
                        "An ask or approval left waiting: { kind: \"waiting\", minutes: 60, channel?: \"#checkout-app\" }. " +
                        "Someone joining the project: { kind: \"joined\", channel: \"#general\" (where its runs start a thread) }; steps may use {person.name}. " +
                        "A form: { kind: \"form\", channel: \"#checkout-app\", title: \"Report a checkout bug\", questions: [{ label: \"What happened\", long?: true, required?: true }] }. " +
                        "A webhook: { kind: \"webhook\", channel: \"#checkout-alerts\" (where its runs post), where?: [{ field: \"severity\", equalTo: \"critical\" }], groupField?: \"alert.name\" }; " +
                        "its address and secret come when a lead turns it on. Reaction, resolved and waiting watch the whole project when channel is left out.",
                    ["properties"] = new JsonObject
                    {
                        ["kind"] = S("string", "post, schedule, reaction, resolved, waiting, joined, form or webhook"), ["channel"] = S("string", "The channel, like #checkout-app."),
                        ["emoji"] = S("string", "A reaction's emoji."), ["resolvedBy"] = S("string", "A resolved thread: only when this agent resolved it (its handle)."),
                        ["minutes"] = S("integer", "How long an ask or approval waits, in minutes (1 to 10080)."),
                        ["title"] = S("string", "A form's title."),
                        ["questions"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject {
                            ["label"] = S("string", "The question."), ["long"] = S("boolean", "A long answer."), ["required"] = S("boolean", "Must be answered (default true).") } }, ["description"] = "A form's questions." },
                        ["where"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject {
                            ["field"] = S("string", "A payload field, dotted."), ["equalTo"] = S("string", "Its value.") } }, ["description"] = "A webhook's conditions." },
                        ["groupField"] = S("string", "A webhook's field that makes two deliveries the same work."),
                        ["days"] = new JsonObject { ["type"] = "array", ["items"] = S("string", "sun, mon, tue, wed, thu, fri or sat"), ["description"] = "A schedule's days." },
                        ["at"] = S("string", "A schedule's time, 24-hour, like 16:00."), ["timeZone"] = S("string", "A schedule's IANA time zone; the server's when left out."),
                        ["contains"] = S("string", "A post's words to look for."), ["notAReply"] = S("boolean", "Only posts that start a conversation."),
                    },
                    ["required"] = new JsonArray("kind"),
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
    static bool? Flag(JsonNode? n) => n?.GetValueKind() switch { System.Text.Json.JsonValueKind.True => true, System.Text.Json.JsonValueKind.False => false, _ => null };

    public static (string, bool, object) Draft(Db db, Automations automations, Mcp.Caller who, JsonObject args)
    {
        // a refusal says why, and keeps what the agent said starts it (CoworkToolCalled's detail), so a wrong call can be told from a wrong check
        (string, bool, object) No(string why) => (why, true, new { why, when = args["when"]?.ToJsonString() });
        AutomationBody body;
        long projectId, forPerson;
        using (var c = db.Open())
        {
            var root = Q.Post(c, who.ThreadId);
            var project = root is null ? null : Q.Channel(c, root.ChannelId)?.ProjectId;
            if (project is not { } p) return No("This thread isn't in a project, so there's nothing to draft an automation for. Automations belong to a project.");
            projectId = p;
            var behalf = c.ExecuteScalar<long?>("SELECT behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
            forPerson = behalf ?? 0;
            var whoAnswers = ((string?)args["whoAnswers"])?.Trim().TrimStart('@');
            if (!string.IsNullOrEmpty(whoAnswers))
            {
                var named = c.ExecuteScalar<long?>("SELECT id FROM members WHERE kind='person' AND removed=0 AND lower(handle)=lower(@whoAnswers)", new { whoAnswers });
                if (named is null) return No($"There's no person with the handle {whoAnswers} here.");
                forPerson = named.Value;
            }
            if (forPerson == 0) return No("Say who answers its asks and approvals (whoAnswers, as @handle): this turn isn't for anyone.");
            long? ChannelId(string? name) => string.IsNullOrWhiteSpace(name) ? null : c.ExecuteScalar<long?>("SELECT id FROM channels WHERE name=@n AND kind='text'", new { n = name.Trim().TrimStart('#') });
            long? AgentId(string? handle) => string.IsNullOrWhiteSpace(handle) ? null : c.ExecuteScalar<long?>("SELECT id FROM members WHERE kind='agent' AND removed=0 AND lower(handle)=lower(@h)", new { h = handle.Trim().TrimStart('@') });
            if (args["when"] is not JsonObject when) return No("Say what starts it (when).");
            var triggerKind = (string?)when["kind"];
            if (triggerKind is not ("post" or "schedule" or "reaction" or "resolved" or "waiting" or "joined" or "form" or "webhook"))
                return No($"Say what starts it: when.kind is post, schedule, reaction, resolved, waiting, joined, form or webhook{(triggerKind is null ? "" : $", not {triggerKind}")}.");
            var channelName = (string?)when["channel"];
            // a reaction, a resolved thread and an ask that waits may watch the whole project: no channel
            long? channel = ChannelId(channelName);
            if (channel is null && string.IsNullOrWhiteSpace(channelName) && triggerKind is not ("reaction" or "resolved" or "waiting"))
                return No($"A {triggerKind} trigger needs a channel (when.channel, like #checkout-app).");
            if (channel is null && !string.IsNullOrWhiteSpace(channelName)) return No($"There's no channel called {channelName}.");
            long? resolvedBy = null;
            if (!string.IsNullOrWhiteSpace((string?)when["resolvedBy"]) && (resolvedBy = AgentId((string?)when["resolvedBy"])) is null)
                return No($"There's no agent called {(string?)when["resolvedBy"]}.");
            var form = when["questions"] is JsonArray qs
                ? new FormSpec((string?)when["title"] ?? "", qs.OfType<JsonObject>().Select(q => new FormQuestion((string?)q["label"] ?? "", Flag(q["long"]) ?? false, Flag(q["required"]) ?? true)).ToArray())
                : triggerKind == "form" ? new FormSpec((string?)when["title"] ?? "", []) : null;
            var where = when["where"] is JsonArray ws ? ws.OfType<JsonObject>().Select(w => new Condition((string?)w["field"] ?? "", (string?)w["equalTo"] ?? "")).ToArray() : null;
            var groupField = (string?)when["groupField"];
            int[]? days = null;
            if (when["days"] is JsonArray ds)
            {
                var list = new List<int>();
                foreach (var d in ds)
                {
                    var i = d?.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)d : Array.IndexOf(Days, ((string?)d ?? "").Trim().ToLowerInvariant()[..Math.Min(3, ((string?)d ?? "").Trim().Length)]);
                    if (i is < 0 or > 6) return No($"{d} isn't a day: use sun, mon, tue, wed, thu, fri or sat.");
                    list.Add(i);
                }
                days = list.ToArray();
            }
            var steps = new List<StepBody>();
            if (args["steps"] is not JsonArray ss || ss.Count == 0) return No("Say what it does (steps).");
            foreach (var s in ss.OfType<JsonObject>())
            {
                var kind = (string?)s["kind"];
                long? agent = null, postIn = null;
                if (kind == "giveWork" && AgentId((string?)s["agent"]) is not { } a) return No($"There's no agent called {(string?)s["agent"] ?? "(none)"}.");
                else if (kind == "giveWork") agent = AgentId((string?)s["agent"]);
                if (kind == "post" && ChannelId((string?)s["channel"]) is not { } pc) return No($"There's no channel called {(string?)s["channel"] ?? "(none)"} to post in.");
                else if (kind == "post") postIn = ChannelId((string?)s["channel"]);
                steps.Add(new StepBody(kind, agent, (string?)s["instruction"], (string?)s["question"], (string?)s["yes"], (string?)s["no"], postIn, (string?)s["text"],
                    s["answerOf"] is JsonNode n && n.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)n : null));
            }
            body = new AutomationBody((string?)args["name"], new TriggerBody(triggerKind, channel, new AuthorBody("anyone", null), (string?)when["contains"],
                    Flag(when["notAReply"]) ?? false, string.IsNullOrWhiteSpace(groupField) ? null : "field", null, days, (string?)when["at"], (string?)when["timeZone"],
                    where, groupField, form, (string?)when["emoji"], when["minutes"] is JsonNode m && m.GetValueKind() == System.Text.Json.JsonValueKind.Number ? (int)m : null, resolvedBy),
                steps.ToArray(), new WhoAnswersBody("person", forPerson));
        }
        var done = automations.Draft(projectId, body, who.AgentId, who.ThreadId, forPerson);
        if (done.Refused is not null) return No($"The draft wasn't saved: {done.Refused}");
        return ($"Drafted \"{body.Name}\". It does nothing until a lead of the project turns it on; a card in this thread lets them review it. Tell the person what you drafted and that a lead turns it on.",
            false, new { automationId = done.Id });
    }
}
