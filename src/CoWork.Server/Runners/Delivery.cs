using System.Text.Json;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>
/// Delivery (Runners, tasks-from-mentions): Send prompt works through Prompts to send (<see cref="Deliveries"/>). When an agent's runner, or a
/// team agent's sandbox for the thread, is connected and the agent is idle in that thread, it wraps the oldest waiting reply with who's speaking,
/// records TurnStarted with the exact prompt and sends it; a team agent's thread with no sandbox connected asks Sandboxing for one.
/// </summary>
public sealed class Delivery(Db db, IEventStore store, RunnerRegistry runners, IHubContext<RunnerHub> runnerHub, SandboxRegistry sandboxConns, Sandboxes sandboxes, ConnectionKinds kinds)
{
    private readonly Db _db = db;
    private readonly IEventStore _store = store;
    private readonly RunnerRegistry _runners = runners;
    private readonly IHubContext<RunnerHub> _runnerHub = runnerHub;
    private readonly SandboxRegistry _sandboxConns = sandboxConns;
    private readonly Sandboxes _sandboxes = sandboxes;
    private readonly ConnectionKinds _kinds = kinds;
    private readonly SemaphoreSlim _lock = new(1, 1);

    /// <summary>A prompt couldn't reach the runner (its turn went back in line): whoever keeps that turn's state lets it go.</summary>
    public event Action<long, long>? NotSent;

    /// <summary>Sends each agent's oldest waiting prompt per thread, if its runner (or the thread's sandbox) is connected and the agent is idle there.</summary>
    public async Task SendPrompts(long agentId)
    {
        List<(long Thread, long? Behalf)> pendingSandboxes = new();
        await _lock.WaitAsync();
        try
        {
            bool teamAgent;
            using (var c = _db.Open()) teamAgent = c.ExecuteScalar<string?>("SELECT placement FROM agents WHERE member_id=@agentId", new { agentId }) == "pool";
            if (!teamAgent && _runners.ConnectionOf(agentId) is null) return;
            var sends = new List<(Deliveries.Row Row, string Turn, DeliverMessage Msg, string Conn)>();
            var needSandbox = new List<(long Thread, long? Behalf)>();
            var stored = _store.Append(ctx =>
            {
                sends.Clear(); needSandbox.Clear();
                var agent = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@agentId", new { agentId }).FirstOrDefault();
                if (agent is null || agent.Removed) return Array.Empty<NewEvent>();
                var record = ctx.Scalar<int>("SELECT record_tool_output FROM agents WHERE member_id=@agentId", new { agentId }) == 1;
                var evs = new List<NewEvent>();
                // the runner catches up from its position: what is queued after it, the oldest per thread, in threads where this agent is idle
                var busy = ctx.Query<long>("SELECT thread_id FROM open_turns WHERE agent_id=@agentId", new { agentId }).ToHashSet();
                // Pause all agents: a paused project's messages wait until its agents are resumed
                busy.UnionWith(ctx.Query<long>(@"SELECT t.root_id FROM threads t JOIN channels c ON c.id=t.channel_id JOIN projects p ON p.id=c.project_id WHERE p.paused_at IS NOT NULL"));
                var seen = new HashSet<long>();
                var loads = new List<NewEvent>();      // after every TurnStarted, so the sends below find theirs by index
                foreach (var r in ctx.Query<Deliveries.Row>(Deliveries.Queued, new { agentId }))
                {
                    if (!seen.Add(r.ThreadId) || busy.Contains(r.ThreadId)) continue;
                    var to = Dispatcher.ConnectionFor(agent, r.ThreadId, _runners, _sandboxConns);
                    if (to is null) { if (agent.IsTeamAgent) needSandbox.Add((r.ThreadId, r.Behalf)); continue; }      // a team agent's thread with no sandbox connected: ask for one
                    var turn = r.Turn ?? "t-" + Guid.NewGuid().ToString("N")[..12];
                    var host = agent.IsTeamAgent ? ctx.Scalar<string?>("SELECT p.name FROM sandboxes s JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@t AND s.agent_id=@agentId", new { t = r.ThreadId, agentId }) : agent.RunnerHost;
                    // Send prompt: the reply wrapped with who's speaking, and TurnStarted records exactly what the agent was sent
                    var (prompt, about) = PromptOf(ctx, r, agent);
                    evs.Add(new NewEvent($"thread-{r.ThreadId}", "TurnStarted", about.Length > 1
                        ? new { agentId, deliveryId = r.Position, host, prompt, postIds = about }
                        : new { agentId, deliveryId = r.Position, host, prompt, postId = about.FirstOrDefault() }, agentId, r.Behalf, turn, r.Position));
                    var (project, where) = WorkspaceOf(ctx, r.ThreadId, agent, forPool: agent.IsTeamAgent);
                    var setup = agent.IsTeamAgent && project is { } sp ? ctx.Scalar<string?>("SELECT setup_command FROM projects WHERE id=@sp", new { sp }) : null;
                    // a team agent's outside tools: each tool connection its project has, through the tool gateway (Connections)
                    var tools = agent.IsTeamAgent && project is { } tp ? ToolGateway.ServersFor(ctx, tp, _kinds) : null;
                    // files sent with the message: the runner fetches them into the workspace before the prompt
                    var attached = r.PostId is { } pid ? ctx.Query<PostFile>("SELECT id, name, size, type FROM files WHERE post_id=@pid ORDER BY created_at", new { pid })
                        .Select(f => new AttachedFile(f.Id, Files.SafeName(f.Name), f.Size)).ToArray() : [];
                    var memory = MemoryFor(ctx, r, agentId, turn, loads);
                    sends.Add((r, turn, new DeliverMessage(r.Position, r.ThreadId, agentId, agent.Handle, agent.Instructions ?? "",
                        JsonSerializer.Deserialize<string[]>(agent.HarnessCommand!)!, agent.AgentFolder ?? "", prompt, record, project, where, string.IsNullOrWhiteSpace(setup) ? null : setup, tools,
                        attached.Length > 0 ? attached : null, memory), to));
                }
                return evs.Concat(loads).ToList();
            });
            for (var i = 0; i < sends.Count; i++)
            {
                var (r, turn, msg, conn) = sends[i];
                // the turn is open (open_turns): what the runner streams for it is taken from now on (Dispatcher.OnStream)
                try { await _runnerHub.Clients.Client(conn).SendAsync("Deliver", msg); }
                catch
                {
                    NotSent?.Invoke(r.ThreadId, agentId);
                    _store.Append(new[] { new NewEvent($"thread-{r.ThreadId}", "TurnInterrupted", new { agentId, requeued = true, reason = "the runner couldn't be reached" }, agentId, r.Behalf, turn, stored[i].Position) });
                }
            }
            pendingSandboxes = needSandbox.ToList();
        }
        finally { _lock.Release(); }
        foreach (var (thread, behalf) in pendingSandboxes) await _sandboxes.Ensure(thread, agentId, behalf);
    }

    /// <summary>What the agent's harness session starts with in the thread (Agents' memory): chosen at its first turn there, and recorded with
    /// ids only (MemoryLoaded); every later turn sends the same memories, so a harness session the runner starts again begins as the first did.
    /// The runner puts it in the first prompt of a harness session only.</summary>
    private static string? MemoryFor(IDecisionContext ctx, Deliveries.Row r, long agentId, string turn, List<NewEvent> loads)
    {
        var started = ctx.Scalar<int>("SELECT COUNT(*) FROM events WHERE stream_id=@s AND type='TurnStarted' AND json_extract(data,'$.agentId')=@agentId",
            new { s = $"thread-{r.ThreadId}", agentId }) > 0;
        if (started)
        {
            var frozen = StartsWith.Frozen(ctx, r.ThreadId, agentId);
            return StartsWith.Render(frozen, StartsWith.ListedAgain(ctx, r.ThreadId, agentId, r.Behalf, frozen.Select(f => f.Memory.Id)));
        }
        var loaded = StartsWith.Choose(ctx, r.ThreadId, agentId, r.Behalf);
        // recorded too when everything went over the budget, so a harness session started again lists the same titles
        if (loaded.Shared.Any() || loaded.Listed.Any(m => m.Layer != MemoryRules.Person))
            loads.Add(new NewEvent($"thread-{r.ThreadId}", "MemoryLoaded", new
            {
                threadId = r.ThreadId, agentId, memoryIds = loaded.Shared.Select(m => m.Memory.Id).ToArray(), tokens = loaded.Tokens, leftOut = loaded.LeftOut,
            }, agentId, r.Behalf, turn));
        // a person's own memories: in their stream, so the thread's says nothing about them (not even how many)
        if (loaded.Person is { } person)
            loads.Add(new NewEvent(MemoryRules.Stream(MemoryRules.Person, person), "MemoryLoaded", new
            {
                threadId = r.ThreadId, agentId, layer = MemoryRules.Person, ownerId = person, personId = person, memoryIds = loaded.Personal.Select(m => m.Memory.Id).ToArray(), tokens = loaded.PersonTokens, leftOut = loaded.PersonLeftOut,
            }, agentId, r.Behalf, turn));
        return StartsWith.Render(loaded.Memories, loaded.Listed);
    }

    /// <summary>The prompt a waiting reply becomes, and the posts it is about: the text stored with a MessageDelivered, or else the post a task took
    /// (a person's, wrapped with its author, and the artifact or canvas it quotes) or everything an agent said in its turn, wrapped with that agent.
    /// Read when it's sent, so an edit or a redaction before then is what the agent sees.</summary>
    private static (string Text, long[] PostIds) PromptOf(IDecisionContext ctx, Deliveries.Row r, MemberRow agent)
    {
        if (r.Text is { } stored) return (stored, r.PostId is { } p ? new[] { p } : Array.Empty<long>());
        var (channelId, channel) = ctx.Query<(long, string)>("SELECT c.id, c.name FROM channels c JOIN threads t ON t.channel_id=c.id WHERE t.root_id=@t", new { t = r.ThreadId }).First();
        if (r.ByAgent is { } by)
        {
            var speaker = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@by", new { by }).First();
            var said = ctx.Query<(long Id, string Body)>(@"SELECT p.id, p.body FROM posts p WHERE p.thread_id=@t AND p.author_id=@by AND p.kind='text'
                AND p.id IN (SELECT json_extract(data,'$.postId') FROM events WHERE stream_id=@s AND type='AgentReplied' AND correlation=@turn) ORDER BY p.id",
                new { t = r.ThreadId, by, s = $"thread-{r.ThreadId}", turn = r.SaidIn }).ToList();
            var saidIds = said.Select(x => x.Id).ToArray();
            return (Dispatcher.Wrap(speaker.Handle, speaker.DisplayName, false, channel, r.ThreadId, string.Concat(said.Select(x => x.Body)),
                soFar: SinceItsLastTurn.Of(ctx, r.ThreadId, channelId, agent.Id, r.Turn, saidIds)), saidIds);
        }
        var post = ctx.Query<PostRow>("SELECT * FROM posts WHERE id=@id", new { id = r.PostId }).First();
        // an automation's instruction (Automations): it speaks as the automation, for whoever answers for its run
        if (post.Meta is { } m && JsonNode.Parse(m)?["automation"] is JsonObject run)
        {
            var forHandle = (long?)run["forId"] is { } f ? ctx.Scalar<string>("SELECT handle FROM members WHERE id=@f", new { f }) : null;
            return (AutomationRuns.Prompt((string?)run["name"] ?? "", (long?)run["n"] ?? 0, forHandle, channel, r.ThreadId, post.Body), new[] { post.Id });
        }
        // a filing round's opening (Library): CoWork gives the librarian the round, which files only the sources waiting for its audience
        if (post.Meta is { } fm && JsonNode.Parse(fm)?["filingRound"] is JsonObject round)
        {
            var library = ctx.Scalar<string>("SELECT display_name FROM members WHERE id=@a", new { a = post.AuthorId }) ?? "The library";
            return (FilingRoundPrompt(library, channel, r.ThreadId, post.Body, (string?)round["audience"] == RoundScope.Public), new[] { post.Id });
        }
        // its author may be a person, an agent or a service (a CI job's post an automation gave work on): a service has a row in members only
        var author = ctx.Query<(string Handle, string DisplayName)>("SELECT handle, display_name FROM members WHERE id=@a", new { a = post.AuthorId }).First();
        // files sent with it: the agent is told where they are in its workspace (its runner fetches them first)
        var files = ctx.Query<PostFile>("SELECT id, name, size, type FROM files WHERE post_id=@id ORDER BY created_at", new { id = post.Id }).ToList();
        // a forum post's title is its question: the agent gets it with the details
        var title = post.ThreadId is null
            ? ctx.Scalar<string?>("SELECT t.title FROM threads t JOIN channels c ON c.id=t.channel_id WHERE t.root_id=@id AND c.kind='forum'", new { id = post.Id }) : null;
        var text = (title is not null && title != post.Body ? $"{title}\n\n{post.Body}" : post.Body) + Files.ForTheAgent(files);
        return (Dispatcher.Wrap(author.Handle, author.DisplayName, agent.OwnerId == post.AuthorId, channel, r.ThreadId, text, QuoteOf(post.Meta), AboutOf(ctx, post, agent.Id),
            post.ThreadId is null ? ContinuesOf(ctx, post.Id) : null, SinceItsLastTurn.Of(ctx, r.ThreadId, channelId, agent.Id, r.Turn, [post.Id])), new[] { post.Id });
    }

    /// <summary>A filing round as the librarian gets it (AGENTS.md rule 4: say who's speaking): from the project's library, about this round's sources only.</summary>
    public static string FilingRoundPrompt(string library, string channel, long thread, string text, bool isPublic)
    {
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");
        return $"<cowork-message from=\"library\" name=\"{Esc(library)}\" channel=\"#{Esc(channel)}\" thread=\"{thread}\" about=\"a filing round CoWork gave you as the librarian: " +
            "read the queue with cowork_filing_queue, which in this thread lists only this round's sources, and confirm, file or skip each. " +
            (isPublic ? "Everyone in the project reads this thread" : "Only this channel's members read this thread") +
            ", so write about nothing else. The project's leads answer your asks here\">" + $"{text.Replace("</cowork-message", "&lt;/cowork-message")}</cowork-message>";
    }

    /// <summary>The archived thread a thread continues (Continue in a new thread), for the post that opened it, or null.</summary>
    private static Dispatcher.Continues? ContinuesOf(IDecisionContext ctx, long root) =>
        ctx.Scalar<long?>("SELECT continues FROM threads WHERE root_id=@root", new { root }) is { } archived
            ? new Dispatcher.Continues(archived, ctx.Scalar<string?>("SELECT title FROM threads WHERE root_id=@archived", new { archived }) is { Length: > 0 } title
                ? title : ThreadList.AutoTitle(ctx.Scalar<string?>("SELECT body FROM posts WHERE id=@archived", new { archived })))
            : null;

    /// <summary>The thread (and post) a side conversation's message is about, from its opening message's meta (the message itself, or the first in
    /// its thread), with the channel that thread is in; and, once the agent has read that thread, how many replies are new since (slice 4).</summary>
    private static Dispatcher.About? AboutOf(IDecisionContext ctx, PostRow post, long agentId)
    {
        var meta = post.ThreadId is { } root ? ctx.Scalar<string?>("SELECT meta FROM posts WHERE id=@root", new { root }) : post.Meta;
        if (meta is null || JsonNode.Parse(meta)?["about"] is not JsonObject a || (long?)a["threadId"] is not { } thread) return null;
        var channel = ctx.Scalar<string?>("SELECT c.name FROM posts p JOIN channels c ON c.id=p.channel_id WHERE p.id=@thread", new { thread }) ?? "";
        var side = post.ThreadId ?? post.Id;
        var upTo = ctx.Scalar<long?>(SideConversations.LastReadSql, new { side, agent = agentId });
        var fresh = upTo is { } u ? ctx.Scalar<int>(SideConversations.NewRepliesSql, new { about = thread, upTo = u }) : 0;
        return new Dispatcher.About(thread, (long?)a["postId"], channel, upTo, fresh);
    }

    /// <summary>The artifact or canvas a post quotes (a reply written under the canvas), from its meta.</summary>
    private static Dispatcher.Quote? QuoteOf(string? meta)
    {
        if (meta is null || JsonNode.Parse(meta)?["quote"] is not JsonObject q) return null;
        return (long?)q["canvasId"] is { } canvas
            ? new Dispatcher.Quote(null, (int?)q["version"] ?? 0, (string?)q["title"] ?? "", null, canvas, (string?)q["kind"],
                Parts: q["parts"] is JsonArray parts ? parts.Select(p => (string?)p).OfType<string>().ToList() : null, TurnInto: (string?)q["turnInto"])
            : new Dispatcher.Quote((long?)q["artifactId"], (int?)q["version"] ?? 0, (string?)q["title"] ?? "", (string?)q["path"]);
    }

    /// <summary>Where a thread works: outside a project, the agent's own folder (null, null); inside one, the project's first workspace this agent
    /// can reach (a repository anywhere, a folder only on its own machine), or none, with the thread's own branch.</summary>
    public static (long? Project, ThreadWorkspace? Where) WorkspaceOf(IDecisionContext ctx, long threadId, MemberRow agent, bool forPool = false)
    {
        var t = ctx.Query<(long ChannelId, string? Slug)>("SELECT channel_id, slug FROM threads WHERE root_id=@threadId", new { threadId }).FirstOrDefault();
        var project = ctx.Scalar<long?>("SELECT project_id FROM channels WHERE id=@ch", new { ch = t.ChannelId });
        if (project is null) return (null, null);
        var slug = t.Slug ?? Projects.Slug(ctx.Scalar<string>("SELECT body FROM posts WHERE id=@threadId", new { threadId }) ?? "", threadId);
        var ws = Projects.FolderFor(ctx.Query<ProjectFolderRow>("SELECT * FROM workspaces WHERE project_id=@project ORDER BY id", new { project }), forPool ? null : agent.RunnerHost);   // a pool's sandboxes reach repositories, not folders on someone's machine
        var branch = Projects.Branch(slug);
        return (project, ws is null
            ? new ThreadWorkspace(null, "none", "none", null, null, null, branch)
            : new ThreadWorkspace(ws.Id, ws.Name, ws.Kind, ws.Url, ws.Branch, ws.Path, branch));
    }
}
