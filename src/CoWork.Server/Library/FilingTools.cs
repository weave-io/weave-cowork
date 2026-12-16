using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// The Library's tools for the librarian (docs/build/library.md, slices 4 and 5): its filing queue, File card, Confirm card, Skip source and the
/// project's topics, for whoever holds the role (anyone else is refused, told who holds it); and cowork_topic_facts, a topic's facts in force and
/// what they replaced, for any agent, from the cards it may see. Members are named by display name, never as @handle: an answer that copies one
/// would mention that agent and give it work.
/// </summary>
public static class FilingTools
{
    public const string QueueTool = "cowork_filing_queue", FileTool = "cowork_file_card", ConfirmTool = "cowork_confirm_card", SkipTool = "cowork_skip_source",
        TopicsTool = "cowork_topics", TopicFactsTool = "cowork_topic_facts";

    static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };
    static JsonObject Strings(string description) => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = description };
    static JsonObject Tool(string name, string description, JsonObject props, params string[] required) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
    };
    const int MaxFactsListed = 40;
    const string ProjectArg = "The project, by name. Default: the one whose library you keep, or this thread's.";

    public static IEnumerable<JsonObject> Definitions() =>
    [
        Tool(QueueTool, "The librarian only: what waits in a project's filing queue, oldest first. Finished sources nobody filed (resolved or archived threads, named document " +
            "versions, artifact versions), each to file with cowork_file_card or skip with cowork_skip_source, and cards agents drafted, to confirm with cowork_confirm_card.",
            new JsonObject { ["project"] = Prop("string", ProjectArg) }),
        Tool(FileTool, "The librarian only: file a card for a source in the filing queue. Read the source first. Search the catalogue (cowork_topic_facts, cowork_catalogue_search) " +
            "for facts it replaces, and link each.",
            new JsonObject
            {
                ["source"] = Prop("string", "The source as the queue names it, like thread-42, document-7-v4 or artifact-9-v2."),
                ["topics"] = Strings($"1 to {Cards.MaxTopics} topics, the project's own where one fits (case doesn't matter); a new one is added to the project."),
                ["facts"] = new JsonObject
                {
                    ["type"] = "array", ["description"] = $"1 to {Cards.MaxFacts} facts, each one dated statement that stands on its own.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["text"] = Prop("string", "One statement, like: Team plan is €12 a seat a month."),
                            ["holdsFrom"] = Prop("string", "The day it holds from, yyyy-mm-dd, if the source says."),
                            ["posts"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["description"] = "The ids of the posts it came from, in the source's thread." },
                            ["replaces"] = Strings("The ids of facts already filed that this one replaces (fact-…)."),
                        },
                        ["required"] = new JsonArray("text"),
                    },
                },
            }, "source", "topics", "facts"),
        Tool(ConfirmTool, "The librarian only: confirm a card an agent drafted as it resolved its thread (card-…, from the filing queue): put it under the project's topics and " +
            "link which of its facts replace facts already filed.",
            new JsonObject
            {
                ["card"] = Prop("string", "The draft's id, card-…."),
                ["topics"] = Strings("Its topics as the project names them. Default: the draft's own."),
                ["replaces"] = new JsonObject
                {
                    ["type"] = "array", ["description"] = "Links: which of the card's facts replaces which fact already filed.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["fact"] = Prop("string", "One of this card's facts, fact-…."), ["replaces"] = Prop("string", "The older fact it replaces, fact-….") },
                        ["required"] = new JsonArray("fact", "replaces"),
                    },
                },
            }, "card"),
        Tool(SkipTool, "The librarian only: take a source out of the filing queue without a card, when it has nothing lasting in it (chat, a question answered for one person).",
            new JsonObject { ["source"] = Prop("string", "The source as the queue names it, like thread-42."), ["why"] = Prop("string", "Why, in a few words.") }, "source", "why"),
        Tool(TopicsTool, "The project's topics: list them (anyone), or, the librarian only, add one, rename one, or merge several into one (their cards move with them).",
            new JsonObject
            {
                ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("list", "add", "rename", "merge"), ["description"] = "Default: list." },
                ["project"] = Prop("string", ProjectArg),
                ["topic"] = Prop("string", "add: the new topic; rename: the topic to rename."),
                ["to"] = Prop("string", "rename: its new name."),
                ["topics"] = Strings("merge: the topics to merge."),
                ["into"] = Prop("string", "merge: the topic they go into."),
            }),
        Tool(TopicFactsTool, "A topic's facts in a project's library: those in force, newest first, and under each the older facts it replaced, with when and where each was decided. " +
            "Only from cards whose sources you may see. Use it for \"what's the latest on …\"; then open only the posts you quote with cowork_read_channel's around.",
            new JsonObject { ["topic"] = Prop("string", "The topic, like Pricing and packaging (case doesn't matter)."), ["project"] = Prop("string", "The project, by name. Default: every project you see it in.") },
            "topic"),
    ];

    // ---- which project ----

    /// <summary>The project a call is about: the one it names, else the only one whose library the caller keeps, else the thread's.</summary>
    static (long? Id, string? Refused) ProjectFor(SqliteConnection c, Mcp.Caller who, JsonObject args)
    {
        if (((string?)args["project"])?.Trim() is { Length: > 0 } asked)
        {
            var named = c.ExecuteScalar<long?>("SELECT id FROM projects WHERE name=@asked COLLATE NOCASE", new { asked });
            return named is null ? (null, $"There's no project called {asked}.") : (named, null);
        }
        var kept = c.Query<long>("SELECT project_id FROM libraries WHERE holder_id=@a AND is_on=1 ORDER BY project_id", new { a = who.AgentId }).ToList();
        if (kept.Count == 1) return (kept[0], null);
        var here = c.ExecuteScalar<long?>("SELECT ch.project_id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@t", new { t = who.ThreadId });
        if (here is { } h && (kept.Count == 0 || kept.Contains(h))) return (h, null);
        if (kept.Count > 1) return (null, $"Say which project: you keep the libraries of {Projects.List(kept.Select(p => Projects.Get(c, p)?.Name ?? $"project {p}").ToList())}.");
        return (null, "This thread isn't in a project: say which project.");
    }

    /// <summary>What the caller reads, as a condition on a channel <c>ch</c>: what it files from in this thread (<see cref="Filing.Channels(IDecisionContext, long, long, RoundScope?)"/>,
    /// the rule Library's commands decide with), so the queue lists only what File card, Confirm card and Skip source accept.</summary>
    public static string Visibility(SqliteConnection c, Mcp.Caller who)
    {
        var d = new ReadContext(c);
        return "ch.id IN (" + string.Join(',', Filing.Channels(d, who.ThreadId, who.AgentId, FilingRounds.ScopeOf(d, who.ThreadId)).DefaultIfEmpty(0)) + ")";
    }

    static string Day(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
    static string Name(SqliteConnection c, long? id) => id is { } m ? Q.Member(c, m)?.DisplayName ?? "someone" : "CoWork";

    // ---- the queue ----

    public static (string, bool, object) Queue(Db db, Mcp.Caller who, JsonObject args)
    {
        using var c = db.Open();
        var round = FilingRounds.ScopeOf(new ReadContext(c), who.ThreadId);
        var (projectId, refused) = round is null ? ProjectFor(c, who, args) : (round.ProjectId, null);
        if (projectId is not { } p) return (refused!, true, new { });
        if (Filing.NotTheLibrarian(new ReadContext(c), p, who.AgentId, out var project) is { } not) return (not, true, new { projectId = p, refused = not });
        var sees = Visibility(c, who);
        var waiting = FilingQueue.Waiting(c, p, who.AgentId, sees);
        if (waiting.Count == 0) return ($"Nothing waits in {project}'s filing queue that you may see.", false, new { projectId = p, waiting = 0 });
        var sb = new StringBuilder();
        sb.Line($"{project}'s filing queue: {waiting.Count} waiting, oldest first. Work through each: confirm a draft, file a source with something lasting in it, skip the rest.");
        foreach (var q in waiting)
        {
            var where = $"in #{q.ChannelName}";
            var finished = $"{q.How} by {Name(c, q.FinishedBy)} on {Day(q.FinishedAt)}";
            if (q.CardId is { } card)
            {
                sb.Line($"- {card}: a card {Name(c, q.DraftedBy)} drafted of {q.Source}, “{q.Title}” {where}, {finished}. To confirm (cowork_confirm_card).");
                var k = Catalogue.Cards(c, who.AgentId, sees, projectId: p, limit: 500).FirstOrDefault(x => x.Id == card);
                if (k is null) { sb.Line("  (its facts are still being filed: read the queue again in a moment)"); continue; }
                sb.Line($"  Topics: {string.Join(", ", k.Topics)}.");
                foreach (var f in k.Facts) sb.Line($"  - {f.Id}{(f.HoldsFrom is null ? "" : $" (from {f.HoldsFrom})")}: {f.Text}");
                continue;
            }
            var read = q.Kind switch
            {
                "document" => $"read it with cowork_doc_read({{ canvasId: {q.RefId} }})",
                "artifact" => $"it's shown in thread {q.ThreadId}; read the thread with cowork_read_channel({{ threadId: {q.ThreadId} }})",
                _ => $"read it with cowork_read_channel({{ threadId: {q.RefId} }})",
            };
            var what = q.Kind switch
            {
                "document" => $"the document “{q.Title}”, version {q.Version}{(q.Name is null ? "" : $" “{q.Name}”")}, {where} (thread {q.ThreadId})",
                "artifact" => $"the artifact “{q.Title}” v{q.Version}, {where} (thread {q.ThreadId})",
                _ => $"the thread “{q.Title}” {where}",
            };
            sb.Line($"- {q.Source}: {what}, {finished}. To file: {read}.");
        }
        var topics = Topics(c, p, who.AgentId, sees);
        sb.Line(topics.Count == 0 ? $"{project} has no topics yet." : $"{project}'s topics: {string.Join(", ", topics.Select(t => t.Name))}.");
        // the facts in force on confirmed cards, with their ids, so a fact filed or confirmed now can say which it replaces without another call
        var inForce = Catalogue.Cards(c, who.AgentId, sees, projectId: p, limit: 30)
            .Where(k => k.Confirmed).SelectMany(k => k.Facts.Where(f => f.ReplacedBy is null).Select(f => (Fact: f, Card: k))).Take(MaxFactsListed).ToList();
        if (inForce.Count > 0)
        {
            sb.Line($"Facts in force in {project}'s library, newest first (a new fact that replaces one of these says so with its id; cowork_topic_facts for a topic's others):");
            foreach (var (f, k) in inForce)
                sb.Line($"- {f.Id} [{string.Join(", ", k.Topics)}]{(f.HoldsFrom is null ? "" : $" (holds from {f.HoldsFrom})")}: {f.Text} (from “{k.Source.Title}”, {k.Id})");
        }
        sb.Line(Mcp.MentionHow);
        return (sb.ToString().TrimEnd(), false, new { projectId = p, waiting = waiting.Count, sources = waiting.Select(q => q.CardId ?? q.Source).ToArray() });
    }

    /// <summary>A project's topics as the caller may know them: those with a card it sees, and those the librarian added (with or without cards).</summary>
    static List<(string Name, int Cards)> Topics(SqliteConnection c, long projectId, long agentId, string visibility)
    {
        var seen = Catalogue.Topics(c, projectId, agentId, visibility).ToDictionary(t => Cards.TopicKey(t.Name), t => (t.Name, t.Cards));
        foreach (var (key, name) in c.Query<(string Key, string Name)>("SELECT key, name FROM library_topics WHERE project_id=@projectId AND added=1", new { projectId }))
            seen.TryAdd(key, (name, 0));
        return seen.Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ---- the librarian's commands ----

    static (string Turn, long? Behalf) TurnOf(IDecisionContext d, Mcp.Caller who) =>
        d.Query<(string Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId }).FirstOrDefault();

    static FilingDecision Run(IEventStore store, Mcp.Caller who, Func<IDecisionContext, Librarian, FilingDecision> decide)
    {
        FilingDecision? decided = null;
        store.Append(d =>
        {
            var turn = TurnOf(d, who);
            decided = decide(d, new Librarian(who.AgentId, who.ThreadId, turn.Behalf, turn.Turn, FilingRounds.ScopeOf(d, who.ThreadId)));
            return decided.Events;
        });
        return decided!;
    }

    static string Notes(FilingDecision r) =>
        (r.NewTopics is { Count: > 0 } added ? $" New {(added.Count == 1 ? "topic" : "topics")} in {r.Project}: {string.Join(", ", added)}." : "")
        + (r.Notes is { Count: > 0 } notes ? " " + string.Join(" ", notes) : "");

    static string Links(FilingDecision r)
    {
        var links = r.Events.Where(e => e.Type == "FactReplaced").Select(e => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(e.Data))!).Select(n => $"{n["factId"]} replaces {n["replaces"]}").ToList();
        return links.Count == 0 ? " No fact replaces another." : $" {string.Join("; ", links)}.";
    }

    public static (string, bool, object) File(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var source = ((string?)args["source"])?.Trim() ?? "";
        var topics = (args["topics"] as JsonArray ?? []).Select(t => t is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList();
        var facts = new List<FactToFile>();
        foreach (var f in args["facts"] as JsonArray ?? [])
        {
            if (f is JsonValue v && v.TryGetValue<string>(out var plain)) { facts.Add(new FactToFile(new FactDraft(plain, null, []), [])); continue; }
            if (f is not JsonObject fo) continue;
            var posts = (fo["posts"] as JsonArray ?? []).Select(p => p is JsonValue pv && pv.TryGetValue<long>(out var id) ? id : 0).Where(id => id > 0).ToList();
            var replaces = fo["replaces"] switch
            {
                JsonArray a => a.Select(x => x is JsonValue xv && xv.TryGetValue<string>(out var s) ? s : null).OfType<string>().Where(s => s.Trim().Length > 0).ToList(),
                JsonValue one when one.TryGetValue<string>(out var s) && s.Trim().Length > 0 => [s],
                _ => new List<string>(),
            };
            facts.Add(new FactToFile(new FactDraft((string?)fo["text"] ?? "", (string?)fo["holdsFrom"], posts), replaces));
        }
        var r = Run(store, who, (d, l) => Filing.FileCard(d, l, source, topics, facts));
        if (r.Refused is { } why) return (why, true, new { source, refused = why });
        var recorded = r.Events.Count(e => e.Type == "FactRecorded");
        var under = r.Events.Where(e => e.Type == "CardFiled").Select(e => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(e.Data))!["topics"]!.AsArray().Select(t => (string?)t)).First();
        return ($"Filed {r.CardId} for {source} in {r.Project}'s library under {string.Join(", ", under)}, with {recorded} {(recorded == 1 ? "fact" : "facts")}.{Links(r)}{Notes(r)}",
            false, new { source, card = r.CardId });
    }

    public static (string, bool, object) Confirm(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var card = ((string?)args["card"])?.Trim() ?? "";
        var topics = args["topics"] is JsonArray ta ? ta.Select(t => t is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList() : null;
        var links = (args["replaces"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(o => new Replacement((string?)o["fact"] ?? "", (string?)o["replaces"] ?? "")).Where(l => l.Fact.Length > 0 && l.Replaces.Length > 0).ToList();
        var r = Run(store, who, (d, l) => Filing.ConfirmCard(d, l, card, topics, links));
        if (r.Refused is { } why) return (why, true, new { card, refused = why });
        var under = r.Events.Where(e => e.Type == "CardConfirmed").Select(e => JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(e.Data))!["topics"]!.AsArray().Select(t => (string?)t)).First();
        return ($"Confirmed {card} in {r.Project}'s library under {string.Join(", ", under)}.{Links(r)}{Notes(r)}", false, new { card });
    }

    public static (string, bool, object) Skip(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        var source = ((string?)args["source"])?.Trim() ?? "";
        var r = Run(store, who, (d, l) => Filing.SkipSource(d, l, source, (string?)args["why"]));
        if (r.Refused is { } why) return (why, true, new { source, refused = why });
        return ($"Skipped {source}: it has left {r.Project}'s filing queue without a card.", false, new { source });
    }

    public static (string, bool, object) TopicsCall(Db db, IEventStore store, Mcp.Caller who, JsonObject args, bool inOpenTurn)
    {
        var action = ((string?)args["action"])?.Trim().ToLowerInvariant() ?? "list";
        long projectId;
        using (var c = db.Open())
        {
            var (p, refused) = ProjectFor(c, who, args);
            if (p is null) return (refused!, true, new { action });
            projectId = p.Value;
            if (action == "list")
            {
                var name = Projects.Get(c, projectId)?.Name ?? "The project";
                var topics = Topics(c, projectId, who.AgentId, Visibility(c, who));
                return (topics.Count == 0 ? $"{name} has no topics you may see yet." : $"{name}'s topics: " + string.Join(", ", topics.Select(t => $"{t.Name} ({t.Cards} {(t.Cards == 1 ? "card" : "cards")})")) + ".",
                    false, new { action, projectId, topics = topics.Count });
            }
        }
        if (action is not ("add" or "rename" or "merge")) return ($"{TopicsTool} takes action list, add, rename or merge.", true, new { action });
        if (!inOpenTurn) return ($"{TopicsTool} changes topics only during your turn in this thread, and you have no open turn there.", true, new { action, openTurn = false });
        var topic = (string?)args["topic"] ?? "";
        var r = action switch
        {
            "add" => Run(store, who, (d, l) => LibraryTopics.Add(d, l, projectId, topic)),
            "rename" => Run(store, who, (d, l) => LibraryTopics.Rename(d, l, projectId, topic, (string?)args["to"] ?? "")),
            _ => Run(store, who, (d, l) => LibraryTopics.Merge(d, l, projectId,
                (args["topics"] as JsonArray ?? []).Select(t => t is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList(), (string?)args["into"] ?? "")),
        };
        if (r.Refused is { } why) return (why, true, new { action, projectId, refused = why });
        var data = JsonNode.Parse(System.Text.Json.JsonSerializer.Serialize(r.Events[0].Data))!;
        return (action switch
        {
            "add" => $"Added the topic {data["topic"]} to {r.Project}'s library.",
            "rename" => $"Renamed the topic {data["topic"]} to {data["to"]} in {r.Project}'s library; its cards moved with it.",
            _ => $"Merged {string.Join(", ", data["topics"]!.AsArray().Select(t => (string?)t))} into {data["into"]} in {r.Project}'s library; their cards are under {data["into"]} now.",
        } + " The project's leads see the change.", false, new { action, projectId });
    }

    // ---- reading a topic's facts ----

    public static (string, bool, object) TopicFacts(Db db, Mcp.Caller who, JsonObject args)
    {
        var topic = ((string?)args["topic"])?.Trim() ?? "";
        if (topic.Length == 0) return ("Say which topic.", true, new { });
        using var c = db.Open();
        List<long> projects;
        if (((string?)args["project"])?.Trim() is { Length: > 0 })
        {
            var (p, refused) = ProjectFor(c, who, args);
            if (p is null) return (refused!, true, new { topic });
            projects = [p.Value];
        }
        else projects = Catalogue.ProjectsWithTopic(c, topic, who.AgentId, Visibility(c, who));
        var found = projects.Select(p => Catalogue.FactsOf(c, p, topic, who.AgentId, Visibility(c, who))).OfType<TopicFacts>().ToList();
        if (found.Count == 0) return ($"No cards under the topic {Cards.TopicName(topic)} in what {who.Handle} may see. Try cowork_catalogue_search with other words.", false, new { topic, found = 0 });
        var sb = new StringBuilder();
        foreach (var t in found)
        {
            sb.Line($"{t.Topic} in {t.Project}'s library: {t.InForce.Count} {(t.InForce.Count == 1 ? "fact" : "facts")} in force, newest first. Cite the posts you quote as [post <id>].");
            foreach (var f in t.InForce) Fact(c, sb, f, "- ", "");
            if (t.Earlier.Count > 0)
            {
                sb.Line("Earlier, replaced:");
                foreach (var f in t.Earlier) Fact(c, sb, f, "- ", "");
            }
        }
        sb.Line(Mcp.MentionHow);
        return (sb.ToString().TrimEnd(), false, new { topic, found = found.Sum(t => t.InForce.Count), projects = found.Select(t => t.ProjectId).ToArray() });
    }

    static void Fact(SqliteConnection c, StringBuilder sb, TopicFact x, string bullet, string indent)
    {
        var f = x.Fact; var k = x.Card;
        var where = k.Source.Kind switch
        {
            "document" => $"the document “{k.Source.Title}” version {k.Source.Version} (thread {k.Source.ThreadId} in #{k.Source.ChannelName})",
            "artifact" => $"the artifact “{k.Source.Title}” v{k.Source.Version} (thread {k.Source.ThreadId} in #{k.Source.ChannelName})",
            _ => $"“{k.Source.Title}” (thread {k.Source.ThreadId} in #{k.Source.ChannelName})",
        };
        var who = k.How == "filed" ? $"filed by {Name(c, k.DraftedBy)}" : k.Confirmed ? $"drafted by {Name(c, k.DraftedBy)}, confirmed" : $"drafted by {Name(c, k.DraftedBy)}, unconfirmed";
        var replaced = f.ReplacedBy is null ? "" : $"; replaced{(f.ReplacedAt is { } at ? $" on {Day(at)}" : "")}";
        var text = f.Text.TrimEnd();
        if (text.Length > 0 && !".!?…".Contains(text[^1])) text += ".";
        sb.Line($"{indent}{bullet}{f.Id}{(f.HoldsFrom is null ? "" : $" (holds from {f.HoldsFrom})")}: {text} Decided {Day(k.SourceAt)} in {where}"
            + $"{(f.Posts.Length == 0 ? "" : $", posts {string.Join(", ", f.Posts)}")}; card {k.Id}, {who}{replaced}.");
        foreach (var older in x.Replaced) Fact(c, sb, older, "- it replaced ", indent + "  ");
    }
}
