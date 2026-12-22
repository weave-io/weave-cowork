using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public abstract record LiveItem;
public sealed record LiveEvents(IReadOnlyList<StoredEvent> Events) : LiveItem;
public sealed record LiveDelta(long ChannelId, object Payload) : LiveItem;

/// <summary>
/// One ordered line to the browsers: every committed event batch and every streamed text delta goes through it,
/// so a delta never overtakes the post it belongs to.
/// </summary>
public sealed class LiveQueue
{
    private readonly Channel<LiveItem> _ch = Channel.CreateUnbounded<LiveItem>(new UnboundedChannelOptions { SingleReader = true });
    public ChannelReader<LiveItem> Reader => _ch.Reader;
    public LiveQueue(IEventStore store) { store.Subscribe(batch => _ch.Writer.TryWrite(new LiveEvents(batch))); }
    public void Delta(long channelId, object payload) => _ch.Writer.TryWrite(new LiveDelta(channelId, payload));
}

public enum EffectKind { PostCreated, PostUpdated, ThreadUpdated, PostDeleted, CanvasUpdated }

/// <summary>What a screen has to change because of an event: a post appears, a post changes, a thread's header changes, a canvas in a thread
/// changes (its <see cref="Id"/> is its row in Canvases in a thread).</summary>
public sealed record Effect(long ChannelId, EffectKind Kind, long Id, long Position);

public static class Effects
{
    public static List<Effect> From(SqliteConnection c, IEnumerable<StoredEvent> events)
    {
        var list = new List<Effect>();
        long? ChannelOfThread(long t) => c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@t", new { t });
        long? ChannelOfPost(long p) => c.ExecuteScalar<long?>("SELECT channel_id FROM posts WHERE id=@p AND deleted=0", new { p });
        void Post(EffectKind kind, long id, long pos) { if (ChannelOfPost(id) is { } ch) list.Add(new Effect(ch, kind, id, pos)); }
        void Thread(long root, long pos) { if (root != 0 && ChannelOfThread(root) is { } ch) list.Add(new Effect(ch, EffectKind.ThreadUpdated, root, pos)); }
        void Canvas(string kind, long id, long pos) { if (ThreadCanvases.RowOf(c, kind, id) is { } row && c.ExecuteScalar<long?>("SELECT channel_id FROM thread_canvases WHERE id=@row", new { row }) is { } ch) list.Add(new Effect(ch, EffectKind.CanvasUpdated, row, pos)); }
        foreach (var e in events)
        {
            var t = ThreadProjection.ThreadOf(e);
            // a canvas in a thread: opened, changed, closed; an artifact (a canvas kind built from Artifacts' own events) shown or redacted
            switch (e.Type)
            {
                case "CanvasOpened": case "CanvasStateChanged": case "CanvasClosed": case "DocumentVersionNamed": case "WhiteboardVersionNamed":
                case "SuggestionMade": case "SuggestionAccepted": case "SuggestionRejected": case "DocumentWriterAllowed": case "DocumentWriterDisallowed":
                case "SourceChanged": case "SourceBroughtIn": case "CommitRequested": case "DocumentWrittenBack": case "WriteBackFailed":
                    if (c.ExecuteScalar<string?>("SELECT kind FROM canvases WHERE id=@id", new { id = e.Long("canvasId") }) is { } kind) Canvas(kind, e.Long("canvasId"), e.Position);
                    break;
                case "ArtifactPublished": case "ArtifactRedacted": Canvas(ArtifactCanvas.Id, e.Long("artifactId"), e.Position); break;
                // an action's ask: its card says what came of it
                case "CanvasActed": case "CanvasActionFailed":
                    if (CanvasActionProjection.AskPostOf(c, e.Long("actionId")) is { } ask) Post(EffectKind.PostUpdated, ask, e.Position);
                    break;
            }
            // a canvas's card in its thread: it appears, then shows each new version
            switch (e.Type)
            {
                case "CanvasOpened" when e.LongOrNull("postId") is { } card: Post(EffectKind.PostCreated, card, e.Position); Thread(e.Long("threadId"), e.Position); break;
                case "CanvasStateChanged": case "CanvasClosed": case "DocumentVersionNamed": case "WhiteboardVersionNamed":
                    if (c.ExecuteScalar<long?>("SELECT post_id FROM canvases WHERE id=@id", new { id = e.Long("canvasId") }) is { } changed) Post(EffectKind.PostUpdated, changed, e.Position);
                    break;
            }
            switch (e.Type)
            {
                case "MessagePosted":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position);
                    if (e.LongOrNull("threadId") is { } root) Thread(root, e.Position);
                    break;
                case "ThreadStarted": Thread(e.Long("rootId"), e.Position); break;
                // a memory an agent saved in a thread (Agents): its card appears, then follows the memory (edited, forgotten, brought back)
                case "MemorySaved" when e.LongOrNull("postId") is { } memoryCard: Post(EffectKind.PostCreated, memoryCard, e.Position); Thread(e.Long("threadId"), e.Position); break;
                case "MemoryEdited": case "MemoryForgotten": case "MemoryRestored": case "MemoryReplaced":
                    if (c.ExecuteScalar<long?>("SELECT post_id FROM memories WHERE id=@id", new { id = e.Str("memoryId") }) is { } memoryPost) Post(EffectKind.PostUpdated, memoryPost, e.Position);
                    break;
                // an automation's approval (Automations): its card appears in the run's thread, then says what came of it
                case "ApprovalAsked": Post(EffectKind.PostCreated, e.Long("postId"), e.Position); Thread(e.Long("threadId"), e.Position); break;
                case "ApprovalGiven": case "ApprovalDeclined": case "ApprovalExpired": Post(EffectKind.PostUpdated, e.Long("postId"), e.Position); Thread(e.Long("threadId"), e.Position); break;
                case "MessageDelivered": case "TaskTookReply": case "TurnStarted": case "ThreadWorkspaceReady": Thread(t, e.Position); break;
                case "ThreadRenamed": case "TurnStopRequested": Thread(t, e.Position); break;
                case "ToolCallStarted": case "PermissionRequested":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                case "MessageDeleted":
                    list.Add(new Effect(e.Long("channelId"), EffectKind.PostDeleted, e.Long("postId"), e.Position));
                    if (e.LongOrNull("threadId") is { } inThread) Thread(inThread, e.Position);        // the thread's reply count changed
                    break;
                case "MessageEdited":
                    Post(EffectKind.PostUpdated, e.Long("postId"), e.Position);
                    if (e.LongOrNull("threadId") is null) Thread(e.Long("postId"), e.Position);       // a thread's opening post: its title may be its first words
                    else Thread(e.Long("threadId"), e.Position);
                    break;
                case "MessagePinned": case "MessageUnpinned":
                case "ReactionAdded": case "ReactionRemoved":
                case "ToolCallDetailed": case "ToolCallFinished": case "MessageRedacted":
                    Post(EffectKind.PostUpdated, e.Long("postId"), e.Position); break;
                case "PermissionGranted": case "PermissionDenied":        // the thread stops waiting for someone
                    Post(EffectKind.PostUpdated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                case "AgentReplied":
                    if (e.Long("segment") == 0) { Post(EffectKind.PostCreated, e.Long("postId"), e.Position); Thread(t, e.Position); }
                    else Post(EffectKind.PostUpdated, e.Long("postId"), e.Position);
                    break;
                case "TurnFailed":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                // a sandbox's starting card appears, then its rows change; the session line follows its state
                case "SandboxRequested":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position);
                    if (e.LongOrNull("afreshFrom") is { } lostCard) Post(EffectKind.PostUpdated, lostCard, e.Position);       // the lost card says who started afresh
                    Thread(t, e.Position); break;
                case "SandboxPlaced":
                    if (e.LongOrNull("postId") is { } placed) Post(EffectKind.PostUpdated, placed, e.Position);
                    foreach (var w in c.Query<long>("SELECT post_id FROM sandboxes WHERE state='waiting' AND post_id IS NOT NULL")) Post(EffectKind.PostUpdated, w, e.Position);     // the queue moved up
                    Thread(t, e.Position); break;
                case "EgressRefused": case "BudgetReached": case "ThreadBudgetRaised":
                    if (e.LongOrNull("postId") is { } created) Post(EffectKind.PostCreated, created, e.Position);
                    Thread(t, e.Position); break;
                case "EgressAllowed": case "EgressDenied":
                    Post(EffectKind.PostUpdated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                case "ThreadResolved":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                // an artifact's card appears; its earlier cards show the new version
                case "ArtifactPublished":
                    Post(EffectKind.PostCreated, e.Long("postId"), e.Position);
                    foreach (var older in ArtifactProjection.CardsOf(c, e.Long("artifactId")).Where(id => id != e.Long("postId"))) Post(EffectKind.PostUpdated, older, e.Position);
                    Thread(t, e.Position); break;
                case "ArtifactRedacted":
                    foreach (var redacted in ArtifactProjection.CardsOf(c, e.Long("artifactId"))) Post(EffectKind.PostUpdated, redacted, e.Position);
                    break;
                case "ThreadReopened": case "SandboxKept": case "SandboxDeleteRequested":
                    foreach (var o in c.Query<long>("SELECT id FROM posts WHERE thread_id=@t AND kind='outcome'", new { t })) Post(EffectKind.PostUpdated, o, e.Position);
                    Thread(t, e.Position); break;
                case "SandboxOffline": Thread(t, e.Position); break;
                // a thread's end: its header, its post's thread line and the list say archived
                case "ThreadArchived": Thread(t, e.Position); break;
                // off the record and back: the thread's banner and its menu follow
                case "ThreadOffTheRecord": case "ThreadOnTheRecord": Thread(t, e.Position); break;
                // a memory moved to another layer: its card says where it is now
                case "MemoryMoved":
                    if (c.ExecuteScalar<long?>("SELECT post_id FROM memories WHERE id=@id", new { id = e.Str("memoryId") }) is { } movedCard) Post(EffectKind.PostUpdated, movedCard, e.Position);
                    break;
                // Connections: what a task may reach changed (the thread's header shows it); access ending says so in the thread
                case "AccessRequested": case "AccessGranted": case "AccessRefused": case "BranchPushed":
                    Thread(e.Long("threadId"), e.Position); break;
                case "AccessEnded": case "OutsideToolCalled":
                    if (e.LongOrNull("postId") is { } ended) Post(EffectKind.PostCreated, ended, e.Position);
                    Thread(e.Long("threadId"), e.Position); break;
                case "SandboxLost":
                    Post(e.Bool("newCard") ? EffectKind.PostCreated : EffectKind.PostUpdated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                case "KeptVolumeLost":
                    Post(EffectKind.PostUpdated, e.Long("postId"), e.Position); Thread(t, e.Position); break;
                case "PoolWentOffline":
                    // resumes waiting for the pool now say it's offline
                    foreach (var w in c.Query<(long Post, long Thread)>("SELECT post_id, thread_id FROM sandboxes WHERE pool_id=@p AND state='waiting' AND post_id IS NOT NULL", new { p = e.Long("poolId") }))
                    { Post(EffectKind.PostUpdated, w.Post, e.Position); Thread(w.Thread, e.Position); }
                    break;
                case "SandboxStarted": case "SandboxResumed": case "SandboxConnected": case "SandboxSuspending": case "SandboxSuspended": case "SandboxFailed": case "SandboxDeleted":
                    if (e.LongOrNull("postId") is { } card) Post(EffectKind.PostUpdated, card, e.Position);
                    if (e.Type == "SandboxSuspending" && e.LongOrNull("linePostId") is { } stopped) Post(EffectKind.PostCreated, stopped, e.Position);     // a done thread's sandbox stopped
                    if (e.Type == "SandboxDeleted") foreach (var o in c.Query<long>("SELECT id FROM posts WHERE thread_id=@t AND kind='outcome'", new { t })) Post(EffectKind.PostUpdated, o, e.Position);
                    Thread(t, e.Position); break;
                // the reply that ends a team agent's turn says what the turn used: it changes with each model call, and when the turn ends
                case "ModelUsageRecorded": case "TurnEnded":
                    if (e.Type == "TurnEnded") Thread(t, e.Position);
                    if (e.Correlation is { } turn && c.ExecuteScalar<long?>("SELECT MAX(id) FROM posts WHERE thread_id=@t AND turn=@turn AND kind='text' AND deleted=0", new { t, turn }) is { } reply)
                        Post(EffectKind.PostUpdated, reply, e.Position);
                    break;
                case "TurnInterrupted":
                    if (e.LongOrNull("postId") is { } notice) Post(EffectKind.PostCreated, notice, e.Position);
                    if (e.Data.TryGetProperty("finalizedPostIds", out var ids)) foreach (var id in ids.EnumerateArray()) Post(EffectKind.PostUpdated, id.GetInt64(), e.Position);
                    Thread(t, e.Position);
                    break;
            }
        }
        return list;
    }
}

/// <summary>The messages browsers get, built from the read tables. `at` is the position of the event that caused the message.</summary>
public sealed class ThreadViews
{
    private readonly Db _db;
    private readonly RunnerRegistry _runners;
    private readonly SandboxRegistry _sandboxes;
    private readonly ConnectionKinds _kinds;
    public ThreadViews(Db db, RunnerRegistry runners, SandboxRegistry sandboxes, ConnectionKinds kinds) { _db = db; _runners = runners; _sandboxes = sandboxes; _kinds = kinds; }

    /// <summary>The post as the app shows it, or null if it is gone (deleted since).</summary>
    public static JsonObject? PostPayload(SqliteConnection c, long id, long? at) => Db.Snapshot(c, () =>
    {
        if (Q.Post(c, id) is null) return null;
        var node = JsonSerializer.SerializeToNode(Q.FullPostDto(c, id))!.AsObject();
        node["at"] = at;
        return node;
    });

    /// <summary>A thread's header, read from one snapshot: the post's title and the thread's are the same title even if a rename commits meanwhile.</summary>
    public object? ThreadUpdated(SqliteConnection c, long rootId, long? at) => Db.Snapshot(c, () =>
    {
        var p = Q.Post(c, rootId);
        if (p is null) return null;
        // `thread`: the thread as the channel list shows it (title, agents, status, last activity), so the list and the full view follow it live
        return (object)new { rootId, channelId = p.ChannelId, post = Q.FullPostDto(c, rootId), agents = ThreadAgentStatus(c, rootId), thread = ThreadList.Of(c, rootId), at };
    });

    public List<object> ThreadAgentStatus(long rootId)
    {
        using var c = _db.Open();
        return ThreadAgentStatus(c, rootId);
    }

    // in the order they joined (rows go in as their events happen, so a rebuild keeps it): Turn into's default when no agent has posted
    List<object> ThreadAgentStatus(SqliteConnection c, long rootId) =>
        c.Query<MemberRow>(Q.MemberSelect + " JOIN thread_agents ta ON ta.agent_id=m.id AND ta.thread_id=@rootId WHERE m.removed=0 ORDER BY ta.rowid", new { rootId })
            .Select(a => (object)new
            {
                id = a.Id, handle = a.Handle, displayName = a.DisplayName, online = a.IsTeamAgent ? _sandboxes.ConnectionOf(a.Id, rootId) is not null : _runners.IsOnline(a.Id),
                placement = a.Placement,
                // Pause all agents: who paused this thread's project
                pausedBy = c.ExecuteScalar<string?>(@"SELECT m.display_name FROM threads t JOIN channels ch ON ch.id=t.channel_id JOIN projects p ON p.id=ch.project_id JOIN members m ON m.id=p.paused_by
                    WHERE t.root_id=@rootId AND p.paused_at IS NOT NULL", new { rootId }),
                usage = a.IsTeamAgent ? c.QueryFirstOrDefault<ThreadUsage>("SELECT COALESCE(SUM(calls),0) AS Calls, COALESCE(SUM(prompt_tokens+completion_tokens),0) AS Tokens, SUM(cost) AS Cost FROM model_usage WHERE thread_id=@rootId AND agent_id=@id", new { rootId, id = a.Id }) : null,
                // a team agent's sandbox for this thread: where it is and what state it's in
                sandbox = a.IsTeamAgent ? c.QueryFirstOrDefault<ThreadSandbox>("SELECT s.state, p.name AS pool, s.starts, p.offline_since AS PoolOfflineSince FROM sandboxes s LEFT JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@rootId AND s.agent_id=@id", new { rootId, id = a.Id }) : null,
                busy = c.ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns WHERE thread_id=@rootId AND agent_id=@id", new { rootId, id = a.Id }) > 0,
                queued = c.ExecuteScalar<int>(Deliveries.QueuedIn, new { agentId = a.Id, stream = $"thread-{rootId}" }),
                queuedPosts = c.Query<long?>(Deliveries.QueuedPostsIn, new { agentId = a.Id, stream = $"thread-{rootId}" }).Where(p => p is not null).ToList(),
                // the thread's last post when its last turn here started (null: it had none), for "is told 3 replies are new" under the reply box
                knowsUpTo = SinceItsLastTurn.UpTo(new ReadContext(c), rootId, a.Id),
                harnessCommand = JsonSerializer.Deserialize<string[]>(a.HarnessCommand!), runnerHost = a.RunnerHost, ownerId = a.OwnerId,
                // what a team agent may reach in this task, and why (Connections): its access, and the project's standing access not used yet
                access = a.IsTeamAgent ? TaskAccessView.Of(c, rootId, a.Id, _kinds) : null,
                // where this thread's work happens, as the runner reported it (null until its first turn there)
                workspace = c.QueryFirstOrDefault<ThreadPlace>("SELECT place, branch, host, sandboxed FROM thread_agents WHERE thread_id=@rootId AND agent_id=@id AND place IS NOT NULL", new { rootId, id = a.Id }),
            }).ToList();
}

public sealed class ThreadUsage { public long Calls { get; set; } public long Tokens { get; set; } public double? Cost { get; set; } }

public sealed class ThreadSandbox { public string State { get; set; } = ""; public string? Pool { get; set; } public int Starts { get; set; } public long? PoolOfflineSince { get; set; } }

public sealed class ThreadPlace { public string? Place { get; set; } public string? Branch { get; set; } public string? Host { get; set; } public bool Sandboxed { get; set; } }

/// <summary>Turns committed events into the SignalR messages the app listens for, each carrying its position.</summary>
public sealed class LivePublisher : BackgroundService
{
    private readonly LiveQueue _queue;
    private readonly Db _db;
    private readonly Realtime _rt;
    private readonly ThreadViews _views;
    private readonly ILogger<LivePublisher> _log;
    public LivePublisher(LiveQueue queue, Db db, Realtime rt, ThreadViews views, ILogger<LivePublisher> log) { _queue = queue; _db = db; _rt = rt; _views = views; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var item in _queue.Reader.ReadAllAsync(ct))
        {
            try
            {
                if (item is LiveDelta d) { await _rt.ToChannel(d.ChannelId, "post-delta", d.Payload); continue; }
                var events = ((LiveEvents)item).Events;
                var sends = new List<(long Channel, string Name, object Payload)>();
                using (var c = _db.Open())
                {
                    var effects = Effects.From(c, events);
                    // one header update per thread per commit; posts in the order they happened
                    var lastThread = effects.Where(e => e.Kind == EffectKind.ThreadUpdated).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.Last());
                    foreach (var ef in effects)
                    {
                        if (ef.Kind == EffectKind.ThreadUpdated)
                        {
                            if (!ReferenceEquals(lastThread[ef.Id], ef)) continue;
                            if (_views.ThreadUpdated(c, ef.Id, ef.Position) is { } p) sends.Add((ef.ChannelId, "thread-updated", p));
                        }
                        else if (ef.Kind == EffectKind.PostDeleted) sends.Add((ef.ChannelId, "post-deleted", new { id = ef.Id, channelId = ef.ChannelId, at = ef.Position }));
                        else if (ef.Kind == EffectKind.CanvasUpdated) { if (ThreadCanvases.Payload(c, ef.Id, ef.Position) is { } canvas) sends.Add((ef.ChannelId, "canvas-updated", canvas)); }
                        else if (ThreadViews.PostPayload(c, ef.Id, ef.Position) is { } payload) sends.Add((ef.ChannelId, ef.Kind == EffectKind.PostCreated ? "post-created" : "post-updated", payload));
                    }
                }
                foreach (var (ch, name, payload) in sends) await _rt.ToChannel(ch, name, payload);
            }
            catch (Exception e) { _log.LogWarning(e, "couldn't push live events"); }
        }
    }
}
