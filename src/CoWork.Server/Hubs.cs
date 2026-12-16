using System.Security.Claims;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>Browsers. A connection hears a channel only if its person may see it.</summary>
[Authorize]
public sealed class AppHub : Hub
{
    private readonly Realtime _rt;
    private readonly Db _db;
    private readonly VoicePresence _voice;
    private readonly VoiceOptions _vo;
    private readonly IEventStore _store;
    private readonly CanvasPresence _presence;
    private readonly SharedDocuments _docs;
    public AppHub(Realtime rt, Db db, VoicePresence voice, VoiceOptions vo, IEventStore store, CanvasPresence presence, SharedDocuments docs)
    { _rt = rt; _db = db; _voice = voice; _vo = vo; _store = store; _presence = presence; _docs = docs; }

    /// <summary>The most events one catch-up replays; further behind than that, the browser reloads what it shows.</summary>
    public const int MaxCatchUp = 5000;

    /// <summary>A browser that reconnects says the last position it saw and gets what it missed, for the channels it may see.
    /// Each message is what the app already applies live (a post to add or replace, a thread header), with the position it came from.</summary>
    public object CatchUp(long after)
    {
        var me = MemberId(Context.User!);
        var head = _store.Head();
        if (after > head) return new { head, truncated = true, messages = Array.Empty<object>() };       // this server is behind the browser: start again
        var events = _store.ReadAll(after, MaxCatchUp + 1);
        if (events.Count > MaxCatchUp) return new { head, truncated = true, messages = Array.Empty<object>() };
        using var c = _db.Open();
        var seen = new Dictionary<long, bool>();
        bool Can(long ch) => seen.TryGetValue(ch, out var v) ? v : seen[ch] = Access.CanSee(c, ch, me);     // checked for every channel an event belongs to
        var posts = new Dictionary<long, Effect>(); var threads = new Dictionary<long, Effect>(); var canvases = new Dictionary<long, Effect>();
        foreach (var ef in Effects.From(c, events).Where(e => Can(e.ChannelId)))
            (ef.Kind switch { EffectKind.ThreadUpdated => threads, EffectKind.CanvasUpdated => canvases, _ => posts })[ef.Id] = ef;
        var views = _rt.Services.GetRequiredService<ThreadViews>();
        // posts oldest first (the order they were created in), then the thread headers
        var messages = posts.Values.OrderBy(e => e.Id)
            .Select(e => e.Kind == EffectKind.PostDeleted ? new { name = "post-deleted", payload = (object?)new { id = e.Id, channelId = e.ChannelId, at = e.Position } }
                : new { name = "post-upsert", payload = (object?)ThreadViews.PostPayload(c, e.Id, e.Position) })
            .Where(m => m.payload is not null).Select(m => (object)m)
            .Concat(threads.Values.OrderBy(e => e.Position).Select(e => (name: "thread-updated", payload: views.ThreadUpdated(c, e.Id, e.Position))).Where(m => m.payload is not null)
                .Select(m => (object)new { m.name, payload = m.payload! }))
            // then the canvases in threads that changed, as they are now (none is new any more: a canvas opens by itself only live)
            .Concat(canvases.Values.OrderBy(e => e.Position).Select(e => ThreadCanvases.Payload(c, e.Id, e.Position, live: false)).Where(p => p is not null).Select(p => (object)new { name = "canvas-updated", payload = p! }))
            .ToList();
        return new { head = events.Count == 0 ? head : events[^1].Position, truncated = false, messages };
    }

    public static long MemberId(ClaimsPrincipal u) => long.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public override async Task OnConnectedAsync()
    {
        await _rt.Connected(MemberId(Context.User!), Context.ConnectionId);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        _rt.Disconnected(MemberId(Context.User!), Context.ConnectionId);
        _docs.FlushFor(MemberId(Context.User!));             // what they typed last is recorded now, not in a couple of seconds
        await Announce(_voice.Leave(Context.ConnectionId));
        await AnnouncePresence(_presence.Leave(Context.ConnectionId));
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>The browser says it joined a voice channel's room. Refused unless the caller may see a voice channel on a server with voice.</summary>
    public async Task JoinVoice(long channelId)
    {
        var me = MemberId(Context.User!);
        using (var c = _db.Open())
        {
            if (!_vo.Enabled) throw new HubException("Voice isn't set up on this server.");
            if (!Access.CanSee(c, channelId, me) || Q.Channel(c, channelId)!.Kind != "voice") throw new HubException("You can't join that channel.");
        }
        await Announce(_voice.Join(Context.ConnectionId, channelId, me));
    }

    public async Task LeaveVoice() => await Announce(_voice.Leave(Context.ConnectionId));

    private Task Announce(IEnumerable<long> channels) =>
        Task.WhenAll(channels.Select(ch => _rt.ToChannel(ch, "voice-presence", new { channelId = ch, memberIds = _voice.Members(ch) })));

    // ---- presence in a thread's canvases (writing together, slice 1): in memory, never recorded ----

    /// <summary>Who is in a thread's canvases now, for a canvas host that opens. Refused unless the caller sees the thread.</summary>
    public object Presence(long threadId)
    {
        using var c = _db.Open();
        if (CanvasPresence.Place(c, threadId, MemberId(Context.User!), null) is null) throw new HubException("You can't see that thread.");
        return _presence.Payload(threadId);
    }

    /// <summary>The browser says where its person is in a thread's canvases: the tab (<c>kind:id</c>; null when they close the canvas), where
    /// in it (what the kind reports; at most 4 KB), and whom they follow. Everyone who sees the thread hears it. Refused unless the caller sees
    /// the thread and the tab is one of its canvases.</summary>
    public async Task Where(long threadId, string? tab, JsonElement? position, long? following)
    {
        if (tab is null) { await AnnouncePresence(_presence.Leave(Context.ConnectionId)); return; }
        if (!CanvasPresence.IsTab(tab)) throw new HubException("That isn't a canvas.");
        if (position is { } p && p.ValueKind != JsonValueKind.Null && p.GetRawText().Length > CanvasPresence.MaxPosition) throw new HubException("That position is too big.");
        var me = MemberId(Context.User!);
        long channel;
        using (var c = _db.Open())
        {
            var place = CanvasPresence.Place(c, threadId, me, tab) ?? throw new HubException("You can't see that thread.");
            if (!place.TabInThread) throw new HubException("That canvas isn't in this thread.");
            channel = place.Channel;
        }
        var at = position is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } ? position : null;
        await AnnouncePresence(_presence.Where(Context.ConnectionId, me, threadId, channel, tab, at, following == me ? null : following));
    }

    /// <summary>"Bring everyone here": asks the people in a thread's canvases to follow the caller (<paramref name="on"/>), or lets them go.
    /// Each can stop at any time. Agents aren't asked: they have no browser.</summary>
    public async Task FollowMe(long threadId, bool on)
    {
        var me = MemberId(Context.User!);
        using (var c = _db.Open())
            if (CanvasPresence.Place(c, threadId, me, null) is null) throw new HubException("You can't see that thread.");
        await Clients.Clients(_presence.SourcesIn(threadId, me)).SendAsync("follow-me", new { threadId, memberId = me, on });
    }

    private Task AnnouncePresence(IEnumerable<(long Thread, long Channel)> threads) =>
        Task.WhenAll(threads.Distinct().Select(t => _rt.ToChannel(t.Channel, "canvas-presence", _presence.Payload(t.Thread))));

    // ---- shared state (writing together, slice 1) ----

    /// <summary>A shared document's whole state (a Yjs update, base64), its canvas's version, who wrote what (Yjs client id → member), and the most
    /// one edit may be (bytes), to open it with; edits since reach the browser as <c>canvas-update</c>, with the clients they brought. Refused unless
    /// the caller sees the canvas's thread.</summary>
    public object OpenDocument(long canvasId)
    {
        SeesCanvas(canvasId);
        try
        {
            var (state, version, authors) = _docs.Open(canvasId);
            return new { canvasId, state = Convert.ToBase64String(state), version, authors = authors.ToDictionary(a => a.Key.ToString(), a => a.Value),
                maxEditBytes = SharedDocuments.MaxUpdateBytes };
        }
        catch (EditRefusedException e) { throw new HubException(e.Message); }
    }

    /// <summary>Edit document: the caller's change to a shared document (a Yjs update, base64), merged and relayed at once to everyone else who sees
    /// the thread, and recorded with their next DocumentEdited. Refused unless the caller sees the canvas's thread.</summary>
    public async Task Edit(long canvasId, string update)
    {
        var me = SeesCanvas(canvasId);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(update); }
        catch (FormatException) { throw new HubException("An edit is a Yjs update, in base64."); }
        try { await _docs.Edit(canvasId, new CanvasActor(me), bytes, Context.ConnectionId); }
        catch (EditRefusedException e) { throw new HubException(e.Message); }
    }

    /// <summary>The caller, if they see the canvas's thread; a canvas they can't see is refused as one that doesn't exist.</summary>
    private long SeesCanvas(long canvasId)
    {
        var me = MemberId(Context.User!);
        using var c = _db.Open();
        if (Canvases.Find(c, canvasId) is not { } row || !Access.CanSee(c, row.ChannelId, me)) throw new HubException($"There's no canvas {canvasId}.");
        return me;
    }

    /// <summary>Ask to hear a channel. Refused unless the caller may see it.</summary>
    public async Task Subscribe(long channelId)
    {
        using var c = _db.Open();
        if (!Access.CanSee(c, channelId, MemberId(Context.User!))) throw new HubException("You can't see that channel.");
        await Groups.AddToGroupAsync(Context.ConnectionId, Realtime.ChannelGroup(channelId));
    }
}

/// <summary>Runners. The token was checked in middleware; the agent id is in the connection's items. A runner inside a sandbox connects with a
/// thread token: its connection is bound to that one thread (`threadId`, `sandboxId` in the items). It hears only that thread's messages and may
/// report only that thread's events.</summary>
public sealed class RunnerHub : Hub
{
    private readonly Dispatcher _d;
    private readonly EndHarnessSessions _ends;
    private readonly ILogger<RunnerHub> _log;
    public RunnerHub(Dispatcher d, EndHarnessSessions ends, ILogger<RunnerHub> log) { _d = d; _ends = ends; _log = log; }
    private long AgentId => (long)Context.GetHttpContext()!.Items["agentId"]!;
    private long? BoundThread => Context.GetHttpContext()!.Items.TryGetValue("threadId", out var t) ? t as long? : null;
    private long? SandboxId => Context.GetHttpContext()!.Items.TryGetValue("sandboxId", out var s) ? s as long? : null;

    public override async Task OnConnectedAsync()
    {
        // its version, if it says it (a runner from before doesn't): recorded with RunnerConnected or SandboxConnected for Where agents run (Hosting)
        var version = RunnerVersion.FromHeader(Context.GetHttpContext()!.Request.Headers[RunnerVersion.Header].ToString());
        if (SandboxId is { } sandbox) await _d.SandboxConnected(sandbox, AgentId, BoundThread!.Value, Context, version);
        else
        {
            var host = Context.GetHttpContext()!.Request.Headers["X-Cowork-Host"].ToString();
            var tokenHash = (string)Context.GetHttpContext()!.Items["runnerTokenHash"]!;
            await _d.RunnerConnected(AgentId, Context.ConnectionId, string.IsNullOrWhiteSpace(host) ? null : host, tokenHash, version);
            _ends.Wake();           // archived threads' harness sessions it hasn't ended yet (End harness sessions)
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (SandboxId is not null) await _d.SandboxDisconnected(AgentId, BoundThread!.Value, Context.ConnectionId);
        else await _d.RunnerDisconnected(AgentId, Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    /// <summary>A sandbox's connection speaks for its own thread only.</summary>
    private void Check(long threadId, string what)
    {
        if (BoundThread is { } t && t != threadId) Refuse(threadId, what, $"This connection is for thread {t} only.");
    }

    /// <summary>A runner speaks for its agent only where the server delivered the agent a message and the turn is open. Anything else is refused:
    /// nothing is stored, the refusal is logged, and the runner is told why.</summary>
    private void Refuse(long threadId, string what, string why)
    {
        _log.LogWarning("Refused agent {AgentId}'s runner: it tried to {What} in thread {ThreadId}. {Why}", AgentId, what, threadId, why);
        throw new HubException(why);
    }
    private const string NoOpenTurn = "This agent has no open turn in that thread: a runner may only speak in a thread where it was delivered a message, until its turn ends.";

    public async Task Stream(StreamEvent e)
    {
        Check(e.ThreadId, $"stream {e.Kind}");
        if (!await _d.OnStream(AgentId, e)) Refuse(e.ThreadId, $"stream {e.Kind}", NoOpenTurn);
    }

    public void RequestPermission(PermissionRequestMsg r)
    {
        Check(r.ThreadId, "ask for permission");
        if (!_d.OnPermission(AgentId, r)) Refuse(r.ThreadId, "ask for permission", NoOpenTurn);
    }

    /// <summary>A personal agent's runner answers EndThread (thread archive): it ended the archived thread's harness session, and says what became of
    /// its worktree. A sandbox's runner never does: archiving deletes its volume.</summary>
    public void HarnessSessionEnded(HarnessSessionEnded r)
    {
        if (SandboxId is not null) Refuse(r.ThreadId, "end a thread's harness session", "A sandbox's runner doesn't end threads: archiving deletes its sandbox's volume.");
        if (!_ends.Ended(AgentId, r)) Refuse(r.ThreadId, "end a thread's harness session", "That thread isn't archived, or this agent isn't in it.");
    }
}
