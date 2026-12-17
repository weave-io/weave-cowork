using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// CoWork's tools for agents, as an MCP server (Streamable HTTP, JSON responses) at <c>/mcp</c>. Every agent's runner passes it to the harness
/// in <c>session/new</c> (brief 7, round 3; AGENTS.md rule 3: agents pull context, we don't inject it). A sandbox authenticates with its
/// thread token; a personal agent's runner with its own token and the thread in <c>X-Cowork-Thread</c> (a thread its agent is in). Every call is for that
/// one thread and is checked against the agent's boundary: it reads and searches only the channels it takes part in, and the only thing it
/// writes is its own thread's outcome. Each call is recorded (`CoworkToolCalled`), refused ones too.
/// </summary>
public sealed class Mcp
{
    public const string Protocol = "2025-06-18";
    private readonly Db _db;
    private readonly IEventStore _store;
    private readonly ProjectionRunner _views;
    private readonly ILogger<Mcp> _log;
    private readonly Artifacts _artifacts;
    private readonly CanvasTools _canvas;
    private readonly AccessTools _access;
    private readonly Automations _automations;
    private readonly Vectors _vectors;
    private readonly DocumentTools _docs;
    private readonly WhiteboardTools _boards;
    /// <summary>Whether a cowork_canvas_read names a whiteboard (not an artifact by its own id).</summary>
    private bool IsWhiteboard(JsonObject args)
    {
        if ((string?)args["kind"] == ArtifactCanvas.Id || args["canvasId"] is not JsonValue v || !v.TryGetValue<long>(out var id)) return false;
        using var c = _db.Open();
        return Canvases.Find(c, id)?.Kind == WhiteboardCanvas.Id;
    }
    public Mcp(Db db, IEventStore store, ProjectionRunner views, Artifacts artifacts, CanvasTools canvas, AccessTools access, Automations automations, DocumentTools docs, WhiteboardTools boards, Vectors vectors, ILogger<Mcp> log)
    { _vectors = vectors; _automations = automations; _db = db; _store = store; _views = views; _artifacts = artifacts; _canvas = canvas; _access = access; _docs = docs; _boards = boards; _log = log; }

    public sealed record Caller(long AgentId, long ThreadId, string Handle);

    public static void Map(WebApplication app)
    {
        app.MapPost("/mcp", (HttpContext ctx, Mcp m) => m.Handle(ctx));
        app.MapGet("/mcp", () => Results.StatusCode(405));            // no server-sent stream: every answer comes back on its request
        app.MapDelete("/mcp", () => Results.Ok());
    }

    /// <summary>Who is calling, for which thread: a thread token, or a personal agent's runner token and a thread its agent is in. Null: refused.</summary>
    public static Caller? Authenticate(SqliteConnection c, string? authorization, string? threadHeader)
    {
        var token = authorization is { } h && h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? h[7..].Trim() : null;
        if (string.IsNullOrEmpty(token)) return null;
        var hash = Tokens.Hash(token);
        if (ThreadTokens.Find(c, hash) is { } t) return new(t.AgentId, t.ThreadId, Q.Member(c, t.AgentId)!.Handle);
        var agent = RunnerTokens.Find(c, hash);
        if (agent is null || !long.TryParse(threadHeader, out var thread)) return null;
        if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM thread_agents WHERE thread_id=@thread AND agent_id=@agent", new { thread, agent }) == 0) return null;
        return new(agent.Value, thread, Q.Member(c, agent.Value)!.Handle);
    }

    private async Task Handle(HttpContext ctx)
    {
        Caller? who;
        using (var c = _db.Open()) who = Authenticate(c, ctx.Request.Headers.Authorization.ToString(), ctx.Request.Headers["X-Cowork-Thread"].ToString());
        if (who is null) { ctx.Response.StatusCode = 401; await ctx.Response.WriteAsJsonAsync(new { error = "CoWork's tools take a thread token, or a runner's token and its thread." }); return; }
        JsonNode? body;
        try { body = await JsonNode.ParseAsync(ctx.Request.Body); } catch { ctx.Response.StatusCode = 400; return; }
        var batch = body as JsonArray;
        var answers = new JsonArray();
        foreach (var msg in batch?.ToList() ?? new List<JsonNode?> { body })
            if (msg is JsonObject o && await Dispatch(who, o) is { } a) answers.Add(a);
        if (answers.Count == 0) { ctx.Response.StatusCode = 202; return; }       // notifications only
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync((batch is null ? answers[0]!.DeepClone() : answers).ToJsonString());
    }

    private async Task<JsonObject?> Dispatch(Caller who, JsonObject m)
    {
        var id = m["id"]?.DeepClone();
        var method = (string?)m["method"];
        if (id is null) return null;                                             // a notification (notifications/initialized …)
        JsonNode? Result(JsonNode r) => new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = r };
        switch (method)
        {
            case "initialize":
                return (JsonObject)Result(new JsonObject
                {
                    ["protocolVersion"] = (string?)m["params"]?["protocolVersion"] ?? Protocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = "cowork", ["version"] = "0.7" },
                    ["instructions"] = InASideConversation(who) ? Instructions + " " + DraftReplies.Instructions : Instructions,
                })!;
            case "ping": return (JsonObject)Result(new JsonObject())!;
            case "tools/list": return (JsonObject)Result(new JsonObject { ["tools"] = Tools(InASideConversation(who)) })!;
            case "tools/call":
            {
                var name = (string?)m["params"]?["name"] ?? "";
                var args = m["params"]?["arguments"] as JsonObject ?? new JsonObject();
                var (text, error, png) = await CallWithImage(who, name, args);
                var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text });
                if (png is not null) content.Add(new JsonObject { ["type"] = "image", ["data"] = png, ["mimeType"] = "image/png" });
                return (JsonObject)Result(new JsonObject { ["content"] = content, ["isError"] = error })!;
            }
            default:
                return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not found: " + method } };
        }
    }

    /// <summary>
    /// What the harness puts in front of the model before it has read any tool's description. Brief 10: OpenCode 2.4.1 calls MCP tools from code
    /// ("code mode") and lists only these instructions up front, so the model guessed <c>cowork_show({ format, content, title })</c> before it
    /// looked the tool up. The call shapes are here, and cowork_show's rule (a path in the workspace, never the content) with them.
    /// Brief 13: and the design guide, read before a page is written (as a skill where the harness has it, else through the tool).
    /// </summary>
    public const string Instructions =
        "CoWork's tools for this thread: cowork_read_channel({ channel?, limit?, threadId?, around?, after? }) reads a channel or a thread you take part in " +
        "(with threadId, around: [postId, …] reads only those posts and the one before and after each, so you read just what you quote; after: postId reads only the posts after it); " +
        "cowork_search({ query, limit? }) searches what you may see: outcomes, documents and artifacts, threads and messages; cowork_catalogue_search({ query?, topic? }) searches what " +
        "projects' libraries filed (cards: topics and dated facts, each from a finished thread), so look there first for what was decided before, and cowork_topic_facts({ topic, project? }) " +
        "gives a topic's facts in force, newest first, with what each replaced; the librarian keeps a library with cowork_filing_queue({ project? }), cowork_confirm_card({ card, topics?, replaces? }), " +
        "cowork_file_card({ source, topics, facts: [{ text, holdsFrom?, posts?, replaces? }] }), cowork_skip_source({ source, why }) and cowork_topics({ action, … }); " +
        "cowork_resolve_thread({ summary, title?, card? }) resolves this thread with an outcome when the work is done, and when the project's library is on, " +
        "card: { topics, facts: [{ text, holdsFrom?, posts? }] } files what it decided or found for others to find; cowork_remember({ text, how, kind?, for?, replaces? }) keeps a lesson for the project so every agent in it starts its next threads knowing it, and what the person you work for tells you (\"from now on …\") for them alone (what to do, not only what went wrong; never a secret), and cowork_forget({ id }) drops one that's wrong; cowork_remind({ when, what }) sets a reminder for whoever gave you this work, for something that can't be done now; cowork_show({ path, title?, open? }) shows people a report, document, image or table you made. cowork_show takes the path of " +
        "a file, never its content: write the file inside your workspace (your working directory) first, for example reports/<name>/index.html, then " +
        "call cowork_show with that path. A file outside the workspace, like one in /tmp, can't be shown. Before you write a page to show, read CoWork's " +
        "design guide: the cowork-design skill if you have it, otherwise cowork_design_guide({}). Pages can't load anything from the internet; fonts come " +
        "from /a/fonts/fonts.css. Canvases beside the thread that you and people share, like a plan to tick: first call cowork_canvas_kinds({}), which " +
        "says which kinds you may open here and the input and state each takes; cowork_canvas_open({ kind, input, title?, state? }) opens one; cowork_canvas_read({ canvasId }) reads one, with what people " +
        "changed since you last read it; cowork_canvas_write({ canvasId, patch, ifVersion }) changes its state with a JSON Patch; cowork_canvas_act({ canvasId, action, input? }) " +
        "runs an action its kind declares (one that asks waits for whoever answers for you). " +
        "A document beside the thread (kind document) is written in by people and agents at the same time: cowork_doc_read({ canvasId }) reads its text " +
        "(Markdown, or code), its open suggestions and who is in it; cowork_doc_suggest({ canvasId, find, replace, before?, after? }) suggests a change, the text " +
        "named by a quote, never an offset; cowork_doc_edit (the same) changes it at once where a person let you write directly, and suggests anywhere else. " +
        "Work that should start by itself (\"every Friday at 16:00\", \"whenever a deploy fails\"): you can't start yourself, so draft it with cowork_draft_automation; it does nothing until a lead of the project turns it on. " +
        "Repositories: use plain git with the repository's https address (`git clone https://<host>/<owner>/<repo>`); you hold no credential and need none, CoWork adds one for what " +
        "this task may use. The project's own repositories need no asking; cowork_find_resources({ query? }) lists what the company's connections " +
        "reach, and cowork_request_access({ resource, level, why }) asks for one (read to clone, write to push). A clone or push without access asks " +
        "by itself and fails until someone allows it: then end your turn, and you get a message when they answer. Push only to your thread's branch " +
        "(cowork/<thread>), and name the person who asked as co-author in each commit (a Co-authored-by line). " +
        "Outside tools (an issue tracker …), when the project has them, are MCP servers of their own beside these, through CoWork and as CoWork: the project's own " +
        "teams you read without asking; a write, or another team, asks by itself and fails until someone allows it, like a clone. " +
        "Your reply is posted as written, so an @handle in it mentions that member, and an agent you mention is given work: when you quote or sum up " +
        "what a tool gave you, name members by their name, without @, and mention someone only to give them work or ask them something on purpose.";

    /// <summary>CoWork's tools for a thread. cowork_draft_reply is offered only in a side conversation (side conversations, slice 5).</summary>
    static JsonArray Tools(bool sideConversation)
    {
        var tools = AllTools();
        if (sideConversation) tools.Add(DraftReplies.Definition());
        return tools;
    }

    static JsonArray AllTools() => new([
        Tool("cowork_read_channel", "Read the latest messages of a channel you may read here (one you take part in that everyone who can talk to you or read this thread may see; by default this thread's channel), oldest first, with who wrote each and which have threads. Give threadId to read one thread instead, and around to read only some of its posts, or after to read only what's new.",
            new JsonObject { ["channel"] = Prop("string", "The channel's name, like #checkout-app. Default: this thread's channel."), ["limit"] = Prop("integer", "How many messages, 1 to 100 (default 30)."),
                ["threadId"] = Prop("integer", "Read this thread (its opening post and replies) instead."),
                ["around"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" },
                    ["description"] = "With threadId: read only these posts (ids from cowork_search) and the post before and after each, oldest first." },
                ["after"] = Prop("integer", "With threadId: read only the posts after this one (the replies that are new since you last read).") }),
        Tool("cowork_search", "Search the conversations you may read here (as for cowork_read_channel): outcomes of resolved threads first, then documents (by their latest named version) and artifacts (by title and path), then threads and messages. Words, \"a phrase\", in:#channel, from:@someone.",
            new JsonObject { ["query"] = Prop("string", "What to look for."), ["limit"] = Prop("integer", "At most this many of each kind (default 8).") }, "query"),
        Tool("cowork_resolve_thread", "Mark this thread done, with an outcome people see on the post, in the thread and in search: a short title and a summary of what was found or done. Use it when the work is finished. " +
            "When the project's library is on, give a card too: its topics and facts go into the library, where people and agents find them later (the answer says whether it was filed).",
            new JsonObject { ["summary"] = Prop("string", "What was found or done, in a few sentences or bullet lines."), ["title"] = Prop("string", "A short title for the outcome (default: the summary's first line)."),
                ["card"] = CatalogueTools.CardProperty() }, "summary"),
        CatalogueTools.SearchDefinition(),
        .. FilingTools.Definitions(),
        Artifacts.ToolDefinition(),
        Tool("cowork_design_guide", "How to design a page you show with cowork_show so it looks chosen for its subject: how much design it needs, palette, type from " +
            "CoWork's font kit, layout, light and dark themes, phone width and copy. Read it before you write a page's HTML or CSS.", new JsonObject()),
        RemindTool.Definition(),
        DraftTool.Definition(),
        Forums.ToolDefinition(),
        .. CanvasTools.Definitions(), .. DocumentTools.Definitions(), .. WhiteboardTools.Definitions(), .. AccessTools.Definitions(), .. MemoryTools.Definitions()]);

    static JsonObject Tool(string name, string description, JsonObject props, params string[] required) => new()
    {
        ["name"] = name, ["description"] = description,
        ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
    };
    static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    /// <summary>Runs a tool for the caller's thread. Returns the text and whether it's an error (a refusal is an error the agent can read).</summary>
    public async Task<(string Text, bool Error)> Call(Caller who, string name, JsonObject args)
    {
        var (text, error, _) = await CallWithImage(who, name, args);
        return (text, error);
    }

    /// <summary>As <see cref="Call"/>, with the image a tool gave besides its text (a screenshot of a preview, PNG in base64), if any.</summary>
    public async Task<(string Text, bool Error, string? Png)> CallWithImage(Caller who, string name, JsonObject args)
    {
        (string Text, bool Error, object Detail) r;
        string? png = null;
        try
        {
            switch (name)
            {
                case "cowork_read_channel": r = Read(who, args); break;
                case "cowork_search": await _views.CatchUpAsync(); r = SearchFor(who, args); break;
                case CatalogueTools.SearchTool: await _views.CatchUpAsync(); r = CatalogueTools.Search(_db, _vectors, who, args); break;
                case FilingTools.TopicFactsTool: await _views.CatchUpAsync(); r = FilingTools.TopicFacts(_db, who, args); break;
                case FilingTools.QueueTool: await _views.CatchUpAsync(); r = FilingTools.Queue(_db, who, args); break;
                case FilingTools.TopicsTool: await _views.CatchUpAsync(); r = FilingTools.TopicsCall(_db, _store, who, args, InOpenTurn(who)); break;
                case FilingTools.FileTool or FilingTools.ConfirmTool or FilingTools.SkipTool when !InOpenTurn(who): r = OutsideATurn(who, name); break;
                case FilingTools.FileTool: r = FilingTools.File(_db, _store, who, args); break;
                case FilingTools.ConfirmTool: r = FilingTools.Confirm(_db, _store, who, args); break;
                case FilingTools.SkipTool: r = FilingTools.Skip(_db, _store, who, args); break;
                case "cowork_resolve_thread" or "cowork_show" or RemindTool.Name or DraftTool.Name or Forums.ToolName or CanvasTools.OpenTool or CanvasTools.WriteTool or CanvasTools.ActTool or DocumentTools.EditTool or DocumentTools.SuggestTool or WhiteboardTools.DrawTool or MemoryTools.RememberTool or MemoryTools.ForgetTool or DraftReplies.Tool when !InOpenTurn(who): r = OutsideATurn(who, name); break;
                case "cowork_resolve_thread": r = Resolve(who, args); break;
                case RemindTool.Name: r = RemindTool.Remind(_db, _store, who, args); break;
                case MemoryTools.RememberTool: r = MemoryTools.Remember(_db, _store, who, args); break;
                case MemoryTools.ForgetTool: r = MemoryTools.Forget(_db, _store, who, args); break;
                case MemoryTools.RecallTool: r = MemoryTools.Recall(_db, who, args); break;
                case DraftTool.Name: r = DraftTool.Draft(_db, _automations, who, args); break;
                case DraftReplies.Tool: r = DraftReplies.Draft(_db, _store, who, args); break;
                case Forums.ToolName: r = Forums.TagTool(_db, _store, who, args); break;
                case "cowork_show": r = await _artifacts.Show(who, args); break;
                case "cowork_design_guide": r = (Skills.Design.Body, false, new { skill = Skills.Design.Name }); break;
                case CanvasTools.KindsTool: r = _canvas.ListKinds(who); break;
                case DocumentTools.ReadTool: r = _docs.Read(who, args); break;
                case DocumentTools.EditTool: r = await _docs.Change(who, args, suggest: false); break;
                case DocumentTools.SuggestTool: r = await _docs.Change(who, args, suggest: true); break;
                case WhiteboardTools.ReadTool: { await _views.CatchUpAsync(); var (t, e, d, image) = _boards.Read(who, args); r = (t, e, d); png = image; break; }
                case WhiteboardTools.DrawTool: r = await _boards.Draw(who, args); break;
                case CanvasTools.OpenTool: r = await _canvas.Open(who, args); break;
                // a whiteboard read through the generic tool gives the board lines, as cowork_board_read does: agents that reach for it still see the board
                case CanvasTools.ReadTool when IsWhiteboard(args): { await _views.CatchUpAsync(); var (t, e, d, image) = _boards.Read(who, args); r = (t, e, d); png = image; break; }
                case CanvasTools.ReadTool: await _views.CatchUpAsync(); r = await _canvas.Read(who, args); break;
                case CanvasTools.WriteTool: r = _canvas.Write(who, args); break;
                case CanvasTools.ActTool: { var (t, e, d, image) = await _canvas.Act(who, args); r = (t, e, d); png = image; break; }
                case AccessTools.FindTool: r = await _access.Find(who, args); break;
                case AccessTools.RequestTool: r = await _access.Request(who, args); break;
                default: return ($"There's no tool called {name}.", true, null);
            }
        }
        catch (Exception e) { _log.LogWarning(e, "cowork tool {Tool} failed", name); r = ($"{name} failed: {e.Message}", true, new { }); }
        // a memory tool's call isn't recorded: whether it saved, and for whom, may be one person's alone (Memory, slice 2)
        if (!MemoryTools.IsMemoryTool(name)) Record(who, name, r.Error, r.Detail);
        return (r.Text, r.Error, png);
    }

    private void Record(Caller who, string tool, bool refused, object detail)
    {
        try
        {
            _store.Append(ctx =>
            {
                var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId }).FirstOrDefault();
                return new[] { new NewEvent($"thread-{who.ThreadId}", "CoworkToolCalled", new { agentId = who.AgentId, tool, refused, detail }, who.AgentId, turn.Behalf, turn.Turn) };
            });
        }
        catch (Exception e) { _log.LogWarning(e, "couldn't record a cowork tool call"); }
    }

    /// <summary>Whether the agent's turn in the caller's thread is open: the tools that write to the thread (an outcome, an artifact) work only
    /// then, like everything else a runner sends for its agent (<see cref="RunnerHub"/>).</summary>
    private bool InOpenTurn(Caller who)
    {
        using var c = _db.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId }) > 0;
    }

    /// <summary>Whether the caller's thread is a side conversation: a person's private conversation with this agent about a thread.</summary>
    private bool InASideConversation(Caller who)
    {
        using var c = _db.Open();
        return SideConversations.Of(c, who.ThreadId) is not null;
    }

    private (string, bool, object) OutsideATurn(Caller who, string tool)
    {
        _log.LogWarning("Refused {Tool} for agent {AgentId} in thread {ThreadId}: it has no open turn there", tool, who.AgentId, who.ThreadId);
        return ($"{tool} works only during {who.Handle}'s turn in thread {who.ThreadId}, and {who.Handle} has no open turn there.", true, new { thread = who.ThreadId, openTurn = false });
    }

    /// <summary>The channel, if the agent may read it from the caller's thread (<see cref="AgentReads"/>): one it takes part in that everyone who
    /// can talk to it there may see.</summary>
    static ChannelRow? Readable(SqliteConnection c, Caller who, long channelId)
    {
        if (!AgentReads.Reads(c, who.ThreadId, who.AgentId, channelId)) return null;
        // in a filing round's thread (Library), only its audience's channels and the round's own: its audience reads the thread
        if (FilingRounds.ScopeOf(new ReadContext(c), who.ThreadId) is { } round
            && channelId != c.ExecuteScalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = who.ThreadId }) && !round.Holds(new ReadContext(c), channelId)) return null;
        return Q.Channel(c, channelId);
    }

    /// <summary>How an agent cites a post it read (side conversations, slice 3): the post's id in brackets, which people's screens turn into a link
    /// to that post. Plain text, so any harness can write it.</summary>
    public const string CiteHow = "To point people to a post you used, write [post <id>] with its id right after what you took from it, like [post 221]: they see it as a link to that post.";

    /// <summary>
    /// How a reply mentions on purpose, said wherever a tool's output carries what members wrote. Posts are read as written, mentions included, and
    /// an agent that quoted or summed one up copied its "@handle" into its reply, which mentioned that agent and gave it work (16 December 2026:
    /// the librarian gave fixer work by quoting "drafted by @fixer"). Rewriting the mention in the output didn't stop it ("Fixer (handle fixer)"
    /// was still written back as @fixer); saying what a mention does did.
    /// </summary>
    public const string MentionHow = "In your reply, @handle mentions that member, and an agent you mention is given work: mention someone only to give them work " +
        "or ask them something on purpose. When you quote or sum up what you read here, name members by their name, without @.";

    /// <summary>
    /// Read on the person's behalf (side conversations, slice 2): when the caller's thread is a side conversation about
    /// <paramref name="threadId"/>, the person it is with and whether they see that thread's channel now; else null. A side conversation is a
    /// thread (<see cref="SideConversations.Of(SqliteConnection, long)"/>). Checked on every read, so it stops as soon as they can't see the thread.
    /// A tension: the agent's boundary widened by a person's, for one thread (crossings.c4).
    /// </summary>
    static (MemberRow Person, bool SeesNow)? SideConversationAbout(SqliteConnection c, Caller who, long threadId, long channelId) =>
        SideConversations.Of(c, who.ThreadId) is { } side && side.About == threadId && Q.Member(c, side.Person) is { Kind: "person" } person
            ? (person, Access.CanSee(c, channelId, side.Person)) : null;

    static string When(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private (string, bool, object) Read(Caller who, JsonObject args)
    {
        using var c = _db.Open();
        var limit = Math.Clamp((int?)args["limit"] ?? 30, 1, 100);
        var sb = new StringBuilder();
        // a service's post (Identity) says it's a service's: content from that job, not someone in the conversation
        // and an automation's (Automations) says it's an automation's: the instruction a lead wrote, not someone in the conversation
        string Name(long id) => Q.Member(c, id)?.DisplayName ?? (Services.Find(c, id) is { } s ? $"{s.Name} (a service)"
            : Automations.Find(c, id) is { } a ? $"{a.Name} (an automation)" : "someone");
        if ((long?)args["threadId"] is { } threadId)
        {
            var root = Q.Post(c, threadId);
            if (root is null || root.ThreadId is not null)
                return (AgentReads.Refusal($"Thread {threadId}", who.Handle), true, new { threadId });
            var tch = Readable(c, who, root.ChannelId);
            MemberRow? behalf = null;
            if (tch is null)
            {
                // not a channel it may read here: only the thread its side conversation is about, while its person sees it
                var side = SideConversationAbout(c, who, threadId, root.ChannelId);
                if (side is { Person: var p, SeesNow: false })
                    return ($"{who.Handle} can't read thread {threadId}: {p.DisplayName}, who this side conversation is with, can't see it now.", true, new { threadId });
                if (side is null) return (AgentReads.Refusal($"Thread {threadId}", who.Handle), true, new { threadId });
                (behalf, tch) = (side.Value.Person, Q.Channel(c, root.ChannelId)!);
            }
            var replies = c.Query<PostRow>(Q.PostSelect + " WHERE p.thread_id=@threadId AND p.kind IN ('text','outcome','artifact','canvas') ORDER BY p.id", new { threadId }).ToList();
            var thread = replies.Prepend(root).ToList();
            var threadReactions = Reactions.Of(c, thread.Select(p => p.Id));
            string Said(PostRow p) => p.Kind switch { "outcome" => "(outcome) " + p.Body, "artifact" => Shown(p), "canvas" => Opened(p), _ => p.Body };
            string Post(PostRow p) => TextLines.Entry($"[{When(p.CreatedAt)}] (post {p.Id}) {Name(p.AuthorId)}: {Said(p)}{Reacted(threadReactions.GetValueOrDefault(p.Id), Name)}");
            if (args["around"] is JsonArray around)
                return Around(threadId, tch, thread, around, behalf?.Id, Post);
            // after: only what came after a post (a side conversation's agent told new-replies reads only those)
            var after = (long?)args["after"];
            var shown = after is { } a ? thread.Where(p => p.Id > a).ToList() : thread;
            ReadInASideConversation(c, who, threadId, shown.Select(p => p.Id).ToList());
            object detail = behalf is null ? new { threadId, channel = tch.Name, after } : new { threadId, channel = tch.Name, after, onBehalfOf = behalf.Id };
            if (after is not null && shown.Count == 0) return ($"Nothing in thread {threadId} after post {after}.", false, detail);
            var archived = ThreadCommands.IsArchived(new ReadContext(c), threadId) ? " (archived: read only)" : "";
            sb.Line(after is null ? $"Thread {threadId} in #{tch.Name}{archived}, oldest first. {CiteHow} {MentionHow}"
                : $"Thread {threadId} in #{tch.Name}{archived}: the {shown.Count} {(shown.Count == 1 ? "post" : "posts")} after post {after}, oldest first. {CiteHow} {MentionHow}");
            foreach (var p in shown)
                sb.Line(Post(p));
            return (sb.ToString().TrimEnd(), false, detail);
        }
        if (args["around"] is JsonArray)
            return ("around reads posts of one thread: give threadId with it.", true, new { });
        if (args["after"] is not null)
            return ("after reads posts of one thread: give threadId with it.", true, new { });
        var asked = ((string?)args["channel"])?.Trim().TrimStart('#').ToLowerInvariant();
        var channelId = string.IsNullOrEmpty(asked) ? c.ExecuteScalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = who.ThreadId })
            : c.ExecuteScalar<long?>("SELECT id FROM channels WHERE name=@asked", new { asked }) ?? 0;
        if (Readable(c, who, channelId) is not { } ch)
            return (AgentReads.Refusal($"#{asked}", who.Handle), true, new { channel = asked });
        var posts = c.Query<PostRow>(Q.PostSelect + " WHERE p.channel_id=@channelId AND p.thread_id IS NULL AND p.kind='text' ORDER BY p.id DESC LIMIT @limit", new { channelId, limit }).Reverse().ToList();
        var project = ch.ProjectId is { } pid ? Projects.Get(c, pid)?.Name : null;
        sb.Line($"#{ch.Name}{(project is null ? "" : $" ({project})")}, the last {posts.Count} messages, oldest first. {MentionHow}");
        var reactions = Reactions.Of(c, posts.Select(p => p.Id));
        foreach (var p in posts)
        {
            sb.Append(TextLines.Entry($"[{When(p.CreatedAt)}] {Name(p.AuthorId)}: {p.Body}{Reacted(reactions.GetValueOrDefault(p.Id), Name)}"));
            if (p.ReplyCount > 0 || p.HasThread) sb.Append($"  (thread {p.Id}, {p.ReplyCount} {(p.ReplyCount == 1 ? "reply" : "replies")}{(ThreadStatus.Of(c, p.Id)?.State is "done" ? ", done" : "")})");
            sb.Line();
        }
        return (sb.ToString().TrimEnd(), false, new { channel = ch.Name, count = posts.Count });
    }

    /// <summary>A side conversation's agent read the thread it's about (slice 4): how far, in the side conversation's own stream. Anywhere else,
    /// nothing. A read is never refused for this.</summary>
    private void ReadInASideConversation(SqliteConnection c, Caller who, long threadId, IReadOnlyList<long> read)
    {
        if (SideConversations.Of(c, who.ThreadId)?.About != threadId) return;      // not a side conversation about it: no write
        try { _store.Append(ctx => SideConversations.ThreadReadByAgent(ctx, who.ThreadId, who.AgentId, threadId, read)); }
        catch (Exception e) { _log.LogWarning(e, "couldn't record how far a side conversation read thread {ThreadId}", threadId); }
    }

    /// <summary>Only the posts asked for and the one before and after each, in the thread's order; "…" where posts are left out.</summary>
    static (string, bool, object) Around(long threadId, ChannelRow ch, IReadOnlyList<PostRow> thread, JsonArray around, long? onBehalfOf, Func<PostRow, string> line)
    {
        var asked = around.Select(n => n is JsonValue v && v.TryGetValue<long>(out var id) ? id : 0).Where(id => id > 0).ToHashSet();
        var at = thread.Select((p, i) => (p.Id, i)).Where(x => asked.Contains(x.Id)).Select(x => x.i).ToList();
        var missing = asked.Except(thread.Select(p => p.Id)).Order().ToList();
        if (at.Count == 0) return ($"None of those posts are in thread {threadId}.", true, new { threadId, missing });
        var shown = at.SelectMany(i => new[] { i - 1, i, i + 1 }).Where(i => i >= 0 && i < thread.Count).Distinct().Order().ToList();
        var sb = new StringBuilder();
        sb.Line($"Thread {threadId} in #{ch.Name}: posts {string.Join(", ", at.Select(i => thread[i].Id))} and the posts beside them, oldest first. {CiteHow} {MentionHow}");
        for (var k = 0; k < shown.Count; k++)
        {
            if (k == 0 ? shown[0] > 0 : shown[k] > shown[k - 1] + 1) sb.Line("…");
            sb.Line(line(thread[shown[k]]));
        }
        if (shown[^1] < thread.Count - 1) sb.Line("…");
        if (missing.Count > 0) sb.Line($"Not in this thread: {string.Join(", ", missing)}.");
        var posts = shown.Select(i => thread[i].Id).ToArray();
        return (sb.ToString().TrimEnd(), false, onBehalfOf is null ? new { threadId, channel = ch.Name, posts } : new { threadId, channel = ch.Name, posts, onBehalfOf });
    }

    /// <summary>A post's reactions at the end of its line: "  (reactions: 👍 Rosa, Sam; 👀 reviewer)".</summary>
    static string Reacted(IReadOnlyList<Reactions.OnPost>? on, Func<long, string> name) =>
        on is not { Count: > 0 } ? "" : $"  (reactions: {string.Join("; ", on.Select(r => $"{r.Emoji} {string.Join(", ", r.MemberIds.Select(name))}"))})";

    /// <summary>An artifact's card, as a line of the thread: what was shown, which version, from where.</summary>
    static string Shown(PostRow p)
    {
        var m = JsonNode.Parse(p.Meta ?? "{}");
        return $"(showed “{p.Body}” v{(int?)m?["version"] ?? 1}, from {(string?)m?["path"]}; artifact {(long?)m?["artifactId"]})";
    }

    /// <summary>A canvas's card, as a line of the thread: which canvas, of which kind, at which version.</summary>
    static string Opened(PostRow p)
    {
        var m = JsonNode.Parse(p.Meta ?? "{}");
        return $"(opened {(string?)m?["kind"]} “{p.Body}”, canvas {(long?)m?["canvasId"]}, now at version {(int?)m?["version"] ?? 1}; read it with cowork_canvas_read)";
    }

    private (string, bool, object) SearchFor(Caller who, JsonObject args)
    {
        var query = (string?)args["query"] ?? "";
        var limit = Math.Clamp((int?)args["limit"] ?? 8, 1, 30);
        using var c = _db.Open();
        var q = SearchQuery.Parse(query);
        if (q.IsEmpty) return ("Say what to search for.", true, new { query });
        var vector = _vectors.Query(q.Terms);
        var res = System.Text.Json.JsonSerializer.SerializeToNode(Search.Run(c, who.AgentId, q, limit, 0, FilingTools.Visibility(c, who), vector))!;      // and in a filing round, its audience only
        // what was found, without its match marks, and indented under its find's line (TextLines.Entry)
        string Clean(string? s) => TextLines.Entry((s ?? "").Replace(Search.HitStart.ToString(), "").Replace(Search.HitEnd.ToString(), ""));
        var sb = new StringBuilder();
        var outcomes = res["outcomes"]!["items"]!.AsArray(); var documents = res["documents"]!["items"]!.AsArray();
        var threads = res["threads"]!["items"]!.AsArray(); var messages = res["messages"]!["items"]!.AsArray();
        var found = outcomes.Count + documents.Count + threads.Count + messages.Count;
        if (found == 0) return ($"Nothing found for \"{query}\" in what {who.Handle} may see.", false, new { query, found = 0 });
        // an archived thread is found like any other, and says so: it's read only, and a follow-up goes in a new thread
        static string Archived(JsonNode? x) => (bool?)x?["archived"] == true ? ", archived" : "";
        if (outcomes.Count > 0) { sb.Line("Outcomes:"); foreach (var o in outcomes) sb.Line($"- {Clean((string?)o!["title"])} (thread {o["threadId"]} in #{o["channelName"]}{Archived(o)}): {Clean((string?)o["snippet"])}"); }
        if (documents.Count > 0) { sb.Line("Documents:"); foreach (var d in documents) sb.Line($"- {Clean((string?)d!["title"])} ({Found(d)}, thread {d["threadId"]} in #{d["channelName"]}{Archived(d)}): {Clean((string?)d["snippet"])}"); }
        if (threads.Count > 0) { sb.Line("Threads:"); foreach (var t in threads) sb.Line($"- thread {t!["rootId"]} in #{t["channelName"]}{Archived(t)}: {Clean((string?)t["title"])}{(t["match"] is JsonObject mm ? $" … post {mm["postId"]}: " + Clean((string?)mm["snippet"]) : "")}"); }
        if (messages.Count > 0) { sb.Line("Messages:"); foreach (var m in messages) sb.Line($"- #{m!["channelName"]}{(m["threadId"] is JsonValue tv ? $" (thread {tv}, post {m["postId"]})" : $" (post {m["postId"]})")}: {Clean((string?)m["snippet"])}"); }
        sb.Line(MentionHow);
        var channels = outcomes.Concat(documents).Concat(threads).Concat(messages).Select(x => (string?)x!["channelName"]).Distinct().ToArray();
        return (sb.ToString().TrimEnd(), false, new { query, found, channels });

        // a document by its canvas and named version (read it with cowork_doc_read); an artifact by its id and version
        static string Found(JsonNode d)
        {
            var v = d["version"];
            return (string?)d["kind"] == "document"
                ? $"document, canvas {d["canvasId"]}{(v is null ? "" : $", version {v["number"]} “{v["name"]}”")}"
                : $"artifact {d["artifactId"]}{(v is null ? "" : $" v{v["number"]}")}";
        }
    }

    /// <summary>The thread is done: an outcome with what was found or done, how long it took, what it used and what became of its branch.</summary>
    private (string, bool, object) Resolve(Caller who, JsonObject args)
    {
        var summary = ((string?)args["summary"] ?? "").Trim();
        if (summary.Length == 0) return ("Give a summary of what was found or done.", true, new { });
        if (summary.Length > 4000) summary = summary[..4000] + "…";
        var title = ((string?)args["title"])?.Trim();
        if (string.IsNullOrEmpty(title)) title = summary.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].TrimStart('-', '*', ' ');
        if (title.Length > 120) title = title[..120].TrimEnd() + "…";
        long postId = 0;
        (string? Turn, long? Behalf) turn = default;
        var stored = _store.Append(ctx =>
        {
            turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId }).FirstOrDefault();
            var (resolved, id) = Outcomes.Resolved(ctx, who.ThreadId, who.AgentId, title, summary, who.AgentId, turn.Behalf, turn.Turn);
            postId = id;
            return new[] { resolved };
        });
        var done = $"Thread {who.ThreadId} is done: \"{title}\". The outcome shows on the post, in the thread and in search.";
        if (CardDraft.From(args["card"]) is not { } card) return (done, false, new { postId, title });

        // Draft card: Library's command, decided on its own after the outcome, so a refused draft never stops the thread resolving
        CardDecision? drafted = null;
        try
        {
            _store.Append(d =>
            {
                drafted = Cards.Decide(d, new DraftCard(who.ThreadId, who.AgentId, card, turn.Behalf, turn.Turn, stored.FirstOrDefault()?.Position));
                return drafted.Events;
            });
        }
        catch (Exception e) { _log.LogWarning(e, "couldn't draft a card for thread {ThreadId}", who.ThreadId); }
        if (drafted is not { CardId: { } cardId })
            return ($"{done} No card was filed: {drafted?.Refused ?? "the library couldn't take it just now."}", false, new { postId, title, card = (string?)null, refused = drafted?.Refused });
        var notes = drafted.Notes.Count == 0 ? "" : " " + string.Join(" ", drafted.Notes);
        return ($"{done} Its card {cardId} is in {drafted.Project}'s library, unconfirmed until the librarian confirms it.{notes}", false, new { postId, title, card = cardId });
    }
}
