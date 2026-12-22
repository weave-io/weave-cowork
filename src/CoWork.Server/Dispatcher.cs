using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>
/// Decides what happens when someone posts or a runner reports, and writes it down as events (the thread's history).
/// The read tables the app shows follow from the events inline. One turn at a time per (thread, agent).
/// </summary>
public sealed class Dispatcher
{
    /// <summary>How long streamed text may go unstored. A crash loses at most this much of an answer.</summary>
    public static int FlushIntervalMs = 5000;
    public const int MaxToolOutputBytes = 64 * 1024;

    private readonly Db _db;
    private readonly IEventStore _store;
    private readonly Realtime _rt;
    private readonly RunnerRegistry _runners;
    private readonly IHubContext<RunnerHub> _runnerHub;
    private readonly LiveQueue _live;
    private readonly ThreadViews _views;
    private readonly SandboxRegistry _sandboxConns;
    private readonly Sandboxes _sandboxes;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ConcurrentDictionary<(long, long), TurnState> _turns = new();

    /// <summary>One agent's turn in one thread, in memory: the text not yet stored, the open tool rows, who started it.</summary>
    private sealed class TurnState
    {
        public readonly object Gate = new();
        public long ThreadId, AgentId, ChannelId;
        public string Turn = ""; public long? Behalf, StartedAt;
        public long? PostId;                         // the text post being written
        public StringBuilder Pending = new(), Said = new();
        public int Segment, RunLen; public long LastFlush;
        public Dictionary<string, long> Tools = new();
        public HashSet<string> MemoryTools = new();  // tool calls that named a memory tool: never shown or stored (Memory, slice 2)
        public Timer? Timer; public bool Closed;
    }

    private readonly Delivery _delivery;

    private sealed class InFlight { public long ThreadId { get; set; } public long ChannelId { get; set; } public string? Turn { get; set; } public long? Behalf { get; set; } public long? Cause { get; set; } }

    public Dispatcher(Db db, IEventStore store, Realtime rt, RunnerRegistry runners, IHubContext<RunnerHub> runnerHub, LiveQueue live, ThreadViews views,
        SandboxRegistry sandboxConns, Sandboxes sandboxes, Delivery delivery)
    {
        _delivery = delivery;
        _delivery.NotSent += (threadId, agentId) => { if (_turns.TryRemove((threadId, agentId), out var st)) lock (st.Gate) Retire(st); };
        _db = db; _store = store; _rt = rt; _runners = runners; _runnerHub = runnerHub; _live = live; _views = views; _sandboxConns = sandboxConns; _sandboxes = sandboxes;
        _sandboxes.Lost += SandboxLost;
    }

    /// <summary>Where a message for this agent in this thread goes: a team agent's sandbox for that thread, else the agent's runner.</summary>
    private string? ConnectionFor(MemberRow agent, long threadId) => ConnectionFor(agent, threadId, _runners, _sandboxConns);

    /// <summary>Where it goes: the connection a message for this agent in this thread goes to.</summary>
    internal static string? ConnectionFor(MemberRow agent, long threadId, RunnerRegistry runners, SandboxRegistry sandboxes) =>
        agent.IsTeamAgent ? sandboxes.ConnectionOf(agent.Id, threadId) : runners.ConnectionOf(agent.Id);

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
    private static readonly Regex MentionRx = new(@"(?<![\w@])@([a-zA-Z0-9][a-zA-Z0-9_-]*)", RegexOptions.Compiled);
    private static string NewTurn() => "t-" + Guid.NewGuid().ToString("N")[..12];

    public static IEnumerable<string> Mentions(string body) => MentionRx.Matches(body).Select(m => m.Groups[1].Value.ToLowerInvariant()).Distinct();

    /// <summary>A reply about what the canvas shows: an artifact (the version the person was looking at, and the path it came from in the agent's
    /// workspace), or another canvas (its id, its kind and the version they were looking at).</summary>
    /// <summary>What a reply written under the canvas is about: an artifact's version, or a canvas at a version (its stream's), with when that
    /// version was made (<see cref="At"/>) and, for a document, the named version it is, if it is one (<see cref="Named"/>, "v2 · Ready for review").
    /// For a whiteboard, the ids of the parts the person had selected (<see cref="Parts"/>, decision 12), and for Turn into a Diagram or a Plan
    /// (decision 6) the kind to make of them (<see cref="TurnInto"/>: "diagram" or "plan", <see cref="MadeFrom.Kinds"/>).</summary>
    public sealed record Quote(long? ArtifactId, int Version, string Title, string? Path, long? CanvasId = null, string? Kind = null, long? At = null, string? Named = null,
        IReadOnlyList<string>? Parts = null, string? TurnInto = null);
    public const int MaxQuotedParts = 50;

    /// <summary>What a side conversation's message is about (Conversation): the thread it was started from, the post in it if it was started from
    /// one, and the channel that thread is in. The agent is told, not given them (rule 3). Once it has read the thread (slice 4), how far
    /// (<see cref="UpTo"/>) and how many replies came after (<see cref="NewReplies"/>), for it to read only those.</summary>
    public sealed record About(long ThreadId, long? PostId, string Channel, long? UpTo = null, int NewReplies = 0);

    /// <summary>The archived thread a new thread continues (Continue in a new thread): its id and title. The agent is told, not given it (rule 3).</summary>
    public sealed record Continues(long ThreadId, string Title);

    /// <summary>The thread a mention is in, for an agent that hears only what mentions it: how many replies are new to it, and the last post there
    /// was when its last turn there started (<see cref="UpTo"/>; null: it had none). The agent is told, not given them (rule 3).</summary>
    public sealed record ThreadSoFar(long? UpTo, int NewReplies);

    /// <summary>AGENTS.md rule 4: say who's speaking (and, for a reply written under the canvas, what about; for a side conversation's message,
    /// which thread and post it is about, for the agent to read with cowork_read_channel when it needs to, and that a reply for it is a draft;
    /// for the post that opened a thread continuing an archived one, which thread, to read the same way; for a mention in a thread, that it can
    /// read all of it and how much is new).</summary>
    public static string Wrap(string handle, string name, bool owner, string channel, long threadId, string text, Quote? quote = null, About? about = null, Continues? continues = null, ThreadSoFar? soFar = null) =>
        $"<cowork-message from=\"@{Esc(handle)}\" name=\"{Esc(name)}\" owner=\"{(owner ? "true" : "false")}\" channel=\"#{Esc(channel)}\" thread=\"{threadId}\"" +
        (continues is null ? "" : $" continues-thread=\"{continues.ThreadId}\" continues=\"a new thread that continues the archived thread “{Esc(continues.Title)}” in #{Esc(channel)}, which nobody posts in any more; read it with cowork_read_channel({{ threadId: {continues.ThreadId} }}) when you need to\"") +
        (soFar is null ? "" : $" new-replies=\"{soFar.NewReplies}\" this-thread=\"{ThisThread(threadId, soFar)}\"") +
        (about is null ? "" : $" about-thread=\"{about.ThreadId}\"" + (about.PostId is { } aboutPost ? $" about-post=\"{aboutPost}\"" : "") +
            (about.UpTo is not null ? $" new-replies=\"{about.NewReplies}\"" : "") +
            $" about=\"a private conversation about a thread in #{Esc(about.Channel)}, which nobody there sees; " + (about.UpTo switch
            {
                null => $"read it with cowork_read_channel({{ threadId: {about.ThreadId} }}) when you need to",
                { } _ when about.NewReplies == 0 => "nothing is new in it since you last read it",
                { } upTo => $"{about.NewReplies} {(about.NewReplies == 1 ? "reply is" : "replies are")} new since you last read it; read only those with cowork_read_channel({{ threadId: {about.ThreadId}, after: {upTo} }}) when you need to",
            }) + "; you never post there from here: when they ask for a reply to send there, write it with cowork_draft_reply\"") +
        (quote switch
        {
            null => "",
            { CanvasId: { } canvas, Kind: WhiteboardCanvas.Id, Parts: { Count: > 0 } made, TurnInto: { } into } =>
                $" canvas=\"{canvas}\" kind=\"whiteboard\" title=\"{Esc(quote.Title)}\" parts=\"{Esc(string.Join(' ', made))}\" turn-into=\"{Esc(into)}\" about=\"{Esc(TurnIntoAbout(name, canvas, made, into))}\"",
            { CanvasId: { } canvas, Kind: WhiteboardCanvas.Id } => $" canvas=\"{canvas}\" kind=\"whiteboard\" title=\"{Esc(quote.Title)}\"" +
                (quote.Parts is { Count: > 0 } parts ? $" parts=\"{Esc(string.Join(' ', parts))}\"" : "") +
                $" about=\"a reply about the whiteboard beside the thread, as it is now{(quote.Parts is { Count: > 0 } ps ? $", about the parts they had selected ({Esc(string.Join(' ', ps))})" : "")}; " +
                $"read it as board lines with cowork_board_read and draw on it with cowork_board_draw. {Esc(WhiteboardTools.CiteHow)}\"",
            { CanvasId: { } canvas, Kind: DocumentCanvas.Id } => $" canvas=\"{canvas}\" kind=\"document\" title=\"{Esc(quote.Title)}\" about=\"a reply about the document beside the thread; read it with cowork_doc_read and change it with cowork_doc_suggest (or cowork_doc_edit where a person let you write directly)\"",
            { CanvasId: { } canvas, Version: 0 } => $" canvas=\"{canvas}\" kind=\"{Esc(quote.Kind ?? "")}\" title=\"{Esc(quote.Title)}\" about=\"a reply about the {Esc(quote.Kind ?? "canvas")} beside the thread, as it is now; read it with cowork_canvas_read\"",
            { CanvasId: { } canvas } => $" canvas=\"{canvas}\" kind=\"{Esc(quote.Kind ?? "")}\" title=\"{Esc(quote.Title)}\" version=\"{quote.Version}\" about=\"a reply about the {Esc(quote.Kind ?? "canvas")} beside the thread, as it was at version {quote.Version}; read it with cowork_canvas_read and change it with cowork_canvas_write\"",
            _ => $" artifact=\"{Esc(quote.Title)}\" version=\"{quote.Version}\" path=\"{Esc(quote.Path ?? "")}\" about=\"a reply about the artifact you showed from {Esc(quote.Path ?? "")}; if you change it, call cowork_show with that path again so people see the new version\"",
        }) +
        $">{text.Replace("</cowork-message", "&lt;/cowork-message")}</cowork-message>";
    /// <summary>What an agent mentioned in a thread is told about it: it hears only what mentions it, it can read all of it, and what's new.</summary>
    private static string ThisThread(long threadId, ThreadSoFar soFar)
    {
        var fresh = $"{soFar.NewReplies} {(soFar.NewReplies == 1 ? "reply is" : "replies are")} new";
        return $"you get only the messages here that mention you; read the whole thread with cowork_read_channel({{ threadId: {threadId} }}) when you need to; " + soFar switch
        {
            { NewReplies: 0, UpTo: null } => "you had no turn here before",
            { NewReplies: 0 } => "nothing else is new in it since your last turn here",
            { UpTo: null } => $"{fresh} to you: you had no turn here before",
            { UpTo: { } upTo } => $"{fresh} since your last turn here; read only what came after it with cowork_read_channel({{ threadId: {threadId}, after: {upTo} }})",
        };
    }

    /// <summary>What a Turn into a Diagram or a Plan asks of the agent (decision 6), in plain words: read the parts, open the canvas from them so it links
    /// back, leave the board as it is.</summary>
    internal static string TurnIntoAbout(string name, long board, IReadOnlyList<string> parts, string into)
    {
        var section = parts.FirstOrDefault(p => BoardLines.IsId(p) && p[0] == 's');
        var ids = string.Join(", ", parts.Select(p => $"\"{p}\""));
        var (words, state) = MadeFrom.Kinds.TryGetValue(into, out var k) ? k : (into, "its state");
        return $"{name} asks you to turn the parts they selected on the whiteboard ({string.Join(" ", parts)}) into {words}, " +
            $"a new canvas beside this thread. Read them with cowork_board_read {{ canvasId: {board}{(section is null ? "" : $", section: \"{section}\"")} }}; " +
            $"then open it with cowork_canvas_open {{ kind: \"{into}\", input: {{ name }}, state: {state}, from: {{ canvasId: {board}, parts: [{ids}] }} }}, " +
            "so it links back to them (cowork_canvas_kinds says more about its state). Leave the whiteboard as it is. " + WhiteboardTools.CiteHow;
    }
    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");

    /// <summary>A direct or group message's channel, for Agents' <see cref="Tasks.Refusal"/>; null for any other channel.</summary>
    private static long? DirectOf(ChannelRow channel) => channel.Kind == "direct" ? channel.Id : null;

    /// <summary>The handle of the agent in a direct message between one person and one agent, where nobody has to mention it; null for a group
    /// message, a direct message between people, or any other channel.</summary>
    internal static string? OnlyAgentIn(IDecisionContext ctx, long channelId)
    {
        var here = ctx.Query<(string Kind, string Handle)>(@"SELECT m.kind, m.handle FROM channel_members cm JOIN members m ON m.id=cm.member_id
            JOIN channels c ON c.id=cm.channel_id AND c.kind='direct' WHERE cm.channel_id=@channelId AND m.removed=0", new { channelId }).ToList();
        return here.Count(x => x.Kind == "agent") == 1 && here.Count(x => x.Kind == "person") == 1 ? here.Single(x => x.Kind == "agent").Handle : null;
    }

    /// <summary>The mention policy's answer for an agent that isn't in the channel: why it can't be reached, "project" (it isn't in the channel's
    /// project) or "channel", and the short reply the event keeps.</summary>
    private static (string Reason, string Reply) Unreachable(IDecisionContext ctx, ChannelRow channel, MemberRow agent)
    {
        if (channel.ProjectId is { } project && WhoAgentsTakeWorkFrom.Grant(ctx, project, agent.Id) is null)
        {
            var name = ctx.Scalar<string>("SELECT name FROM projects WHERE id=@project", new { project }) ?? "this project";
            return ("project", $"{agent.Handle} isn't in {name}. A lead can add it in the project's settings.");
        }
        return ("channel", $"{agent.Handle} isn't in #{channel.Name}. Whoever manages #{channel.Name} can add it in the channel's settings.");
    }

    /// <summary>
    /// The mention policy (Conversation): each agent a post or an agent's reply mentions. In the channel: Give work (Agents decides; a new task
    /// takes the post as its first prompt), and Take reply for a task it already had. Not in it: MentionUnreachable, for whoever asked. A thread's
    /// agents that the post doesn't mention don't get it: people talk to each other there too (decided 22 December 2026). Returns the agents that
    /// took the work, and those whose task took the post as a prompt (their runners have something to send).
    /// </summary>
    /// <param name="byAgent">The agent whose reply this is (its turn <paramref name="saidIn"/>), or null for a person's post.</param>
    private static (List<MemberRow> Took, List<long> Prompted) MentionPolicy(IDecisionContext ctx, Batch batch, ChannelRow channel, long root, long postId,
        IReadOnlyCollection<string> mentions, long authorId, long? behalf, WorkCause cause, int? causeIdx, List<(MemberRow Agent, string Reason, string Reply)> unreachable,
        long? byAgent = null, string? saidIn = null)
    {
        var took = new List<MemberRow>();
        var reply = (long agent) => Tasks.TakeReply(ctx, batch, new TakeReply(agent, root, postId, channel.ProjectId, behalf ?? 0, cause, byAgent, saidIn, DirectOf(channel)), causeIdx);
        var audience = ctx.Query<long>("SELECT member_id FROM channel_audience WHERE channel_id=@ch", new { ch = channel.Id }).ToHashSet();
        if (mentions.Count > 0)
            foreach (var a in ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.kind='agent' AND m.removed=0 ORDER BY m.id")
                         .Where(a => a.Id != authorId && mentions.Contains(a.Handle.ToLowerInvariant())))
            {
                if (!audience.Contains(a.Id)) { var (reason, text) = Unreachable(ctx, channel, a); unreachable.Add((a, reason, text)); continue; }
                var given = Tasks.GiveWork(ctx, batch, new GiveWork(a.Id, postId, root, channel.Id, channel.ProjectId, behalf ?? 0, cause, DirectOf(channel) is not null), causeIdx, askedBy: byAgent, askedInTurn: saidIn);
                if (!given.Accepted) continue;
                took.Add(a);
                reply(a.Id);         // a task it already had takes the post as a reply (a new one already took it as its first prompt)
            }
        var prompted = took.Select(a => a.Id).Where(a => batch.Knows($"{Tasks.Stream(root, a)} took {postId}")).ToList();
        return (took, prompted);
    }

    /// <summary>
    /// Give work from somewhere other than a mention (an automation): <paramref name="agentId"/> is given the work post <paramref name="postId"/> asks
    /// for (any post: a person's, a service's, an automation's), for <paramref name="forPerson"/>, who answers its asks, because of
    /// <paramref name="cause"/>. The same Give work the mention policy sends: an accepted task opens the post's thread with the agent in it, and the
    /// post is its prompt. It doesn't check that the agent is in the post's channel (the sender decides that). Answered by
    /// <see cref="WorkGiven"/>: refused with <see cref="WorkRefusal"/> (owner, members, runner: recorded as WorkRefused in the task's stream, so the
    /// person sees a private line; no agent or no post: nothing recorded).
    /// </summary>
    public async Task<WorkGiven> GiveWork(long postId, long agentId, long forPerson, WorkCause cause, bool forTheProject = false)
    {
        var given = new WorkGiven(agentId, 0, WorkRefusal.NoPost);
        await _lock.WaitAsync();
        try
        {
            _store.Append(ctx =>
            {
                var batch = new Batch();
                var post = ctx.Query<PostRow>("SELECT * FROM posts WHERE id=@postId AND deleted=0", new { postId }).FirstOrDefault();
                if (post is null) { given = new WorkGiven(agentId, 0, WorkRefusal.NoPost); return batch.Events; }
                var channel = ctx.Query<ChannelRow>("SELECT * FROM channels WHERE id=@c", new { c = post.ChannelId }).First();
                var project = channel.ProjectId;
                var root = post.ThreadId ?? post.Id;
                given = Tasks.GiveWork(ctx, batch, new GiveWork(agentId, postId, root, post.ChannelId, project, forPerson, cause, DirectOf(channel) is not null, forTheProject));
                if (given.Accepted) Tasks.TakeReply(ctx, batch, new TakeReply(agentId, root, postId, project, forPerson, cause, Direct: DirectOf(channel), ForTheProject: forTheProject));
                return batch.Events;
            });
        }
        finally { _lock.Release(); }
        if (given.Accepted) await _delivery.SendPrompts(agentId);
        return given;
    }

    // ---- people → agents ---------------------------------------------------

    /// <summary>A person posts. One transaction records the post and, if agents should hear it, the thread, who joined and what was delivered to each.
    /// Returns the post's id (a thread's id is its root post's id).</summary>
    /// <summary>
    /// A person's post (or reply). With a client id the author already used, it is that post: nothing is recorded again, so no agent is asked
    /// twice. Returns the post's id, or null when the client id was used for a post in another channel or thread.
    /// </summary>
    /// <summary>A new post in a forum (slice 11): its title and tags.</summary>
    public sealed record ForumPost(string Title, IReadOnlyList<string> Tags);

    /// <param name="about">For a side conversation's first message: the thread (and post) it is about. Recorded on MessagePosted.</param>
    /// <param name="continues">Continue in a new thread (thread archive): the archived thread this new post's thread continues. The post opens
    /// that thread whoever it mentions, and its ThreadStarted says which thread it continues.</param>
    public async Task<long?> Post(long authorId, long channelId, long? threadId, string body, Quote? quote = null, string? clientId = null, IReadOnlyList<PostFile>? files = null,
        ForumPost? forum = null, About? about = null, long? continues = null)
    {
        long postId = 0; var elsewhere = false; var toPump = new List<long>();
        await _lock.WaitAsync();
        try
        {
            _store.Append(ctx =>
            {
                toPump.Clear(); elsewhere = false;
                var batch = new Batch();
                if (clientId is not null && ctx.Query<PostRow>("SELECT id, channel_id, thread_id FROM posts WHERE author_id=@authorId AND client_id=@clientId", new { authorId, clientId }).FirstOrDefault() is { } sent)
                {
                    postId = sent.Id; elsewhere = sent.ChannelId != channelId || sent.ThreadId != threadId;
                    return batch.Events;
                }
                if (threadId is { } inThread && ThreadCommands.IsArchived(ctx, inThread)) throw new ThreadArchivedException(inThread);     // nobody posts in an archived thread
                var author = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@authorId", new { authorId }).First();
                var channel = ctx.Query<ChannelRow>("SELECT * FROM channels WHERE id=@channelId", new { channelId }).First();
                postId = ctx.NextId("posts");
                var mentions = Mentions(body).ToArray();
                object posted = quote is null ? new { postId, channelId, threadId, body = body, mentions, clientId }
                    : quote.CanvasId is { } canvasId
                        ? new { postId, channelId, threadId, body = body, mentions, clientId, quote = quote.Parts is { Count: > 0 }
                            ? (object)new { canvasId, kind = quote.Kind, version = quote.Version, title = quote.Title, at = quote.At, named = quote.Named, parts = quote.Parts }
                            : new { canvasId, kind = quote.Kind, version = quote.Version, title = quote.Title, at = quote.At, named = quote.Named } }
                        : new { postId, channelId, threadId, body = body, mentions, clientId, quote = (object)new { artifactId = quote.ArtifactId, version = quote.Version, title = quote.Title, path = quote.Path } };
                // Turn into a Diagram or a Plan: the quote says what to make of the parts
                if (quote?.TurnInto is { } into)
                {
                    var node = JsonSerializer.SerializeToNode(posted, WebJson)!.AsObject();
                    node["quote"]!["turnInto"] = into;
                    posted = node;
                }
                // files sent with it: the post carries them, and each agent it goes to is told where they are in its workspace
                if (files is { Count: > 0 })
                {
                    var node = JsonSerializer.SerializeToNode(posted, WebJson)!.AsObject();
                    node["files"] = JsonSerializer.SerializeToNode(files, WebJson);
                    posted = node;
                }
                // a side conversation's first message: the thread (and post) it is about
                if (about is not null)
                {
                    var node = JsonSerializer.SerializeToNode(posted, WebJson)!.AsObject();
                    node["about"] = new JsonObject { ["threadId"] = about.ThreadId, ["postId"] = about.PostId };
                    posted = node;
                }
                batch.Posts[postId] = forum?.Title ?? body;         // what a thread opened on it is named by: a forum post's title

                // posting decides only the post (and a reply's thread, when it is the first reply to a post)
                var root = threadId ?? postId;
                if (threadId is not null && ctx.Scalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@root", new { root }) == 0)
                    ThreadCommands.OpenThread(ctx, batch, root, channelId, authorId);
                var causeIdx = batch.Add(new NewEvent(threadId is null ? $"channel-{channelId}" : $"thread-{root}", "MessagePosted", posted, authorId));

                // Continue in a new thread: the post is a thread of its own, which continues the archived one, whoever it mentions
                if (continues is { } archived && threadId is null)
                    ThreadCommands.OpenThread(ctx, batch, postId, channelId, authorId, causeIdx, continues: archived);

                // a forum post is a thread of its own, named by its title and tagged, whoever answers it
                if (forum is not null && threadId is null)
                {
                    ThreadCommands.OpenThread(ctx, batch, postId, channelId, authorId, causeIdx);
                    batch.Add(new NewEvent($"thread-{postId}", "ThreadRenamed", new { threadId = postId, channelId, title = forum.Title }, authorId, CausedByIndex: causeIdx));
                    foreach (var tag in forum.Tags) batch.Add(Forums.Tagged(postId, channelId, tag, authorId, causeIdx));
                }

                // who the post asks: its mentions, and in two places an agent nobody had to mention. The post records what was written.
                var asked = mentions;
                // a forum: the agent that answers every new post first gets each one as if it had been mentioned
                if (channel.Kind == "forum" && threadId is null && channel.AnsweredBy is { } first
                    && ctx.Scalar<string?>("SELECT handle FROM members WHERE id=@first AND removed=0", new { first }) is { } firstHandle)
                    asked = mentions.Append(firstHandle.ToLowerInvariant()).Distinct().ToArray();
                // a direct message between one person and one agent, side conversations included: each message is for the agent. One that isn't a
                // reply opens a thread of its own (one piece of work, one harness session)
                if (OnlyAgentIn(ctx, channelId) is { } only)
                    asked = mentions.Append(only.ToLowerInvariant()).Distinct().ToArray();

                // the mention policy: each mentioned agent in the channel is given the work (an accepted task opens the thread and joins it; one it
                // already has takes the reply)
                var unreachable = new List<(MemberRow Agent, string Reason, string Reply)>();
                var (took, prompted) = MentionPolicy(ctx, batch, channel, root, postId, asked, authorId, authorId, new WorkCause(), causeIdx, unreachable);
                toPump.AddRange(prompted);

                // each agent a mention gave the work to says it took it with 👀 on the post, instead of an "on it" (everyday conversation, slice 1)
                foreach (var a in took.Where(a => a.Id != author.Id))
                    batch.Add(new NewEvent(threadId is null ? $"channel-{channelId}" : $"thread-{root}", "ReactionAdded",
                        new { postId, channelId, threadId, emoji = Reactions.TookIt }, a.Id, authorId, CausedByIndex: causeIdx));

                // the mention policy, for an agent that isn't in the channel: only whoever asked is told, in a private line (decided 12 December 2026)
                foreach (var (a, reason, reply) in unreachable)
                    batch.Add(new NewEvent($"thread-{root}", "MentionUnreachable", new
                    {
                        agentId = a.Id, ownerId = a.OwnerId, channelId, projectId = channel.ProjectId, postId = ctx.NextId("posts"), askedIn = postId, reason, reply,
                    }, a.Id, authorId, CausedByIndex: causeIdx));
                return batch.Events;
            });
        }
        finally { _lock.Release(); }
        foreach (var a in toPump.Distinct()) await _delivery.SendPrompts(a);
        return elsewhere ? null : postId;
    }

    /// <summary>
    /// Its author edits a post (everyday conversation, slice 3): MessageEdited, with the new words, in the post's stream. With
    /// <paramref name="tellAgents"/>, each agent this post was given to (that still takes work from its author here) gets the new words as a
    /// reply marked as an edit, so it doesn't go on from the old ones. Returns why not, or null.
    /// </summary>
    public async Task<string?> Edit(long authorId, long postId, string body, bool tellAgents)
    {
        string? error = null; var toPump = new List<long>();
        await _lock.WaitAsync();
        try
        {
            _store.Append(ctx =>
            {
                error = null; toPump.Clear();
                var batch = new Batch();
                var p = ctx.Query<PostRow>("SELECT * FROM posts WHERE id=@postId AND deleted=0", new { postId }).FirstOrDefault();
                if (p is null) { error = "not found"; return batch.Events; }
                if (p.AuthorId != authorId) { error = "forbidden"; return batch.Events; }
                if (p.Kind != "text") { error = "kind"; return batch.Events; }
                if (p.ThreadId is { } inThread && ThreadCommands.IsArchived(ctx, inThread)) { error = "archived"; return batch.Events; }     // an archived thread never changes again
                if (p.Body == body) return batch.Events;
                var author = ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@authorId", new { authorId }).First();
                var channel = ctx.Query<ChannelRow>("SELECT * FROM channels WHERE id=@ch", new { ch = p.ChannelId }).First();
                var root = p.ThreadId ?? p.Id;
                var told = new List<MemberRow>();
                if (tellAgents)
                    foreach (var agentId in AgentsGiven(ctx, root, postId))
                        if (ctx.Query<MemberRow>(Q.MemberSelect + " WHERE m.id=@agentId AND m.removed=0", new { agentId }).FirstOrDefault() is { } a
                            && Tasks.Refusal(ctx, a, channel.ProjectId, authorId, DirectOf(channel)) is null) told.Add(a);
                var edited = batch.Add(new NewEvent(p.ThreadId is null ? $"channel-{p.ChannelId}" : $"thread-{p.ThreadId}", "MessageEdited",
                    new { postId, channelId = p.ChannelId, threadId = p.ThreadId, body, mentions = Mentions(body).ToArray(), toldAgentIds = told.Select(a => a.Id).ToArray() }, authorId));
                foreach (var a in told)
                {
                    var text = Wrap(author.Handle, author.DisplayName, a.OwnerId == author.Id, channel.Name, root,
                        $"I edited the message I gave you. It now says:\n\n{body}").Replace("<cowork-message ", "<cowork-message edited=\"true\" ");
                    var delivered = batch.Add(new NewEvent($"thread-{root}", "MessageDelivered", new { agentId = a.Id, postId, chained = false, edit = true, text }, null, authorId, NewTurn(), CausedByIndex: edited));
                    ThreadCommands.ReopenThread(ctx, batch, root, authorId, causedByIndex: delivered);      // new work for a done thread opens it again
                    toPump.Add(a.Id);
                }
                // an agent mentioned for the first time in the edit goes through the mention policy, as a new post's mention does; removing a
                // mention stops nobody
                var toldHandles = told.Select(a => a.Handle.ToLowerInvariant()).ToHashSet();
                var added = Mentions(body).Except(Mentions(p.Body)).Where(h => !toldHandles.Contains(h)).ToArray();
                if (added.Length > 0)
                {
                    batch.Posts[p.Id] = body;
                    var unreachable = new List<(MemberRow Agent, string Reason, string Reply)>();
                    var (took, prompted) = MentionPolicy(ctx, batch, channel, root, p.Id, added, authorId, authorId, new WorkCause(), edited, unreachable);
                    toPump.AddRange(prompted);
                    foreach (var a in took)
                        batch.Add(new NewEvent(Q.StreamOf(p), "ReactionAdded", new { postId = p.Id, channelId = channel.Id, threadId = p.ThreadId, emoji = Reactions.TookIt }, a.Id, authorId, CausedByIndex: edited));
                    foreach (var (a, reason, reply) in unreachable)
                        batch.Add(new NewEvent($"thread-{root}", "MentionUnreachable", new
                        {
                            agentId = a.Id, ownerId = a.OwnerId, channelId = channel.Id, projectId = channel.ProjectId, postId = ctx.NextId("posts"), askedIn = p.Id, reason, reply,
                        }, a.Id, authorId, CausedByIndex: edited));
                }
                return batch.Events;
            });
        }
        finally { _lock.Release(); }
        foreach (var a in toPump.Distinct()) await _delivery.SendPrompts(a);
        return error;
    }

    /// <summary>The agents a post was given to as a prompt: a task took it (TaskTookReply), or a stored MessageDelivered of it.</summary>
    private static IEnumerable<long> AgentsGiven(IDecisionContext ctx, long root, long postId) =>
        ctx.Query<long>(@"SELECT DISTINCT json_extract(data,'$.agentId') FROM events WHERE json_extract(data,'$.postId')=@postId
            AND ((stream_id=@s AND type='MessageDelivered') OR (type='TaskTookReply' AND json_extract(data,'$.threadId')=@root))", new { s = $"thread-{root}", root, postId });

    public async Task RunnerConnected(long agentId, string conn, string? host, string tokenHash, RunnerVersion? version = null)
    {
        // the version is an added field: a runner from before says none, and the event keeps its old shape
        object data = version is null ? new { agentId, host } : new { agentId, host, version = RunnerVersions.ForEvent(version) };
        _store.Append(new[] { new NewEvent($"agent-{agentId}", "RunnerConnected", data, agentId) });
        FailInFlight(agentId, "the runner went offline during this turn");     // a turn in flight when the last runner died can't be resumed
        _runners.Set(agentId, conn);                                           // only now can a delivery be sent: it can't be mistaken for one of the old turns
        // The token was checked when the connection was let in, and the runner already counts as connected (SignalR finishes the handshake before
        // the hub hears of it). A removal or a disconnect in between found no connection to cut off; now that one would, check the token again and
        // cut the runner off here if it no longer opens the door.
        if (!StillOpens(agentId, tokenHash))
        {
            if (_runners.Remove(agentId, conn)) await _runnerHub.Clients.Client(conn).SendAsync("Revoked");
            return;
        }
        await _rt.ToAll("bootstrap-changed");
        await BroadcastAgentThreads(agentId);
        await _delivery.SendPrompts(agentId);
    }

    bool StillOpens(long agentId, string tokenHash)
    {
        using var c = _db.Open();
        return RunnerTokens.Find(c, tokenHash) == agentId;
    }

    /// <summary>The runner inside a sandbox connected with its thread token: the thread's queued message can go. Its version, if it says one (the
    /// sandbox image's runner build; one from before says none), goes in SandboxConnected for Where agents run.</summary>
    public async Task SandboxConnected(long sandboxId, long agentId, long threadId, HubCallerContext context, RunnerVersion? version = null)
    {
        _store.Append(ctx =>
        {
            var s = ctx.Query<SandboxRow>("SELECT * FROM sandboxes WHERE id=@sandboxId", new { sandboxId }).FirstOrDefault();
            if (s is null) return Array.Empty<NewEvent>();
            // the version is an added field: a runner from before says none, and the event keeps its old shape
            object data = version is null ? new { sandboxId, agentId, postId = s.PostId } : new { sandboxId, agentId, postId = s.PostId, version = RunnerVersions.ForEvent(version) };
            return new[] { new NewEvent($"thread-{threadId}", "SandboxConnected", data, agentId, s.RequestedBy) };
        });
        FailInFlight(agentId, "the sandbox's runner reconnected during this turn", threadId);
        _sandboxConns.Returned(sandboxId);
        _sandboxConns.Set(agentId, threadId, new SandboxRegistry.Entry(context.ConnectionId, sandboxId, context));
        await BroadcastThread(threadId);
        await _delivery.SendPrompts(agentId);
    }

    /// <summary>The runner inside a sandbox dropped. Its pool may be going away (the turn then waits for the pool, decision 2 of
    /// mockups/cowork/pool-offline-decisions.html) or its container died (the pool reports it): the turn stays as it is until one of them says
    /// which, or the grace period passes (<see cref="Sandboxes.CheckPools"/>).</summary>
    public async Task SandboxDisconnected(long agentId, long threadId, string conn)
    {
        var entry = _sandboxConns.Get(agentId, threadId);
        if (entry is null || !_sandboxConns.Remove(agentId, threadId, conn)) return;
        _sandboxConns.Gone(entry.SandboxId, agentId, threadId, Db.Now());
        await BroadcastThread(threadId);          // its harness session's line says it's reconnecting
    }

    /// <summary>A sandbox went away while a turn may have been running in it. Paused: the message goes back in line and waits for the resume.
    /// Otherwise its container died: the message is tried once more (the sandbox resumes on its volume and the runner loads the session), and
    /// the turn fails the second time (the design's "When things go wrong").</summary>
    public async Task SandboxLost(long agentId, long threadId, PoolAway? away = null)
    {
        _turns.TryGetValue((threadId, agentId), out var st);
        var requeued = false;
        lock (st?.Gate ?? new object())
        {
            var close = st is null ? null : CloseEvent(st);
            _store.Append(ctx =>
            {
                requeued = false;
                var open = ctx.Query<InFlight>("SELECT o.thread_id, t.channel_id, o.turn, o.behalf, o.cause FROM open_turns o JOIN threads t ON t.root_id=o.thread_id WHERE o.thread_id=@threadId AND o.agent_id=@agentId",
                    new { threadId, agentId }).FirstOrDefault();
                if (open is null) return Array.Empty<NewEvent>();
                var evs = new List<NewEvent>(); if (close is not null) evs.Add(close);
                // tool calls that were running when it went won't finish now
                foreach (var tool in ctx.Query<(long Id, string? ToolId)>(@"SELECT id, json_extract(meta,'$.toolId') FROM posts WHERE thread_id=@threadId AND author_id=@agentId AND kind='tool'
                    AND json_extract(meta,'$.status')='running'", new { threadId, agentId }))
                    evs.Add(new NewEvent($"thread-{threadId}", "ToolCallFinished", new { postId = tool.Id, toolId = tool.ToolId, status = "failed" }, agentId, open.Behalf, open.Turn, open.Cause));
                var handle = ctx.Scalar<string>("SELECT handle FROM members WHERE id=@agentId", new { agentId }) ?? "the agent";
                var pausedBy = ctx.Scalar<string?>(@"SELECT m.display_name FROM threads t JOIN channels c ON c.id=t.channel_id JOIN projects p ON p.id=c.project_id JOIN members m ON m.id=p.paused_by
                    WHERE t.root_id=@threadId AND p.paused_at IS NOT NULL", new { threadId });
                var turn = open.Turn ?? NewTurn();
                if (away is not null)
                {
                    // its pool went away: not the sandbox's fault, so the turn goes back in line without using up its retry
                    requeued = true;
                    evs.Add(new NewEvent($"thread-{threadId}", "TurnInterrupted", new { agentId, channelId = open.ChannelId, postId = ctx.NextId("posts"), requeued = true,
                        reason = away.How switch
                        {
                            PoolAway.Restarted => $"{handle}'s turn stopped: {away.Pool} restarted. It runs again now.",
                            PoolAway.Removed => $"{handle}'s turn stopped: {away.Pool} was removed.",
                            _ => $"{handle}'s turn stopped: {away.Pool} went offline. It runs again when {away.Pool} is back.",
                        } }, agentId, open.Behalf, turn, open.Cause));
                    return evs;
                }
                if (pausedBy is not null)
                {
                    requeued = true;
                    evs.Add(new NewEvent($"thread-{threadId}", "TurnInterrupted", new { agentId, channelId = open.ChannelId, postId = ctx.NextId("posts"), requeued = true,
                        reason = $"Paused by {pausedBy}. {handle} picks this up again when the agents are resumed." }, agentId, open.Behalf, turn, open.Cause));
                    return evs;
                }
                var delivered = ctx.Scalar<long?>("SELECT causation FROM events WHERE position=@cause", new { cause = open.Cause });
                var restarts = ctx.Scalar<int>(@"SELECT COUNT(*) FROM events i JOIN events s ON s.position=i.causation
                    WHERE i.type='TurnInterrupted' AND json_extract(i.data,'$.restart')=1 AND s.causation=@delivered", new { delivered });
                if (restarts == 0)
                {
                    requeued = true;
                    evs.Add(new NewEvent($"thread-{threadId}", "TurnInterrupted", new { agentId, channelId = open.ChannelId, postId = ctx.NextId("posts"), requeued = true, restart = true,
                        reason = $"{handle}'s sandbox stopped unexpectedly. Trying again." }, agentId, open.Behalf, turn, open.Cause));
                }
                else evs.Add(new NewEvent($"thread-{threadId}", "TurnFailed", new { agentId, channelId = open.ChannelId, postId = ctx.NextId("posts"),
                    reason = $"{handle}'s sandbox stopped unexpectedly again, so this turn ended.", ended = true }, agentId, open.Behalf, turn, open.Cause));
                return evs;
            });
            if (st is not null) { Retire(st); _turns.TryRemove((threadId, agentId), out _); }
        }
        await BroadcastThread(threadId);
        if (requeued) await _delivery.SendPrompts(agentId);
    }

    /// <summary>An agent went online or offline: every thread it's in shows its new status.</summary>
    public async Task BroadcastAgentThreads(long agentId)
    {
        List<long> threads;
        using (var c = _db.Open()) threads = c.Query<long>("SELECT thread_id FROM thread_agents WHERE agent_id=@agentId", new { agentId }).ToList();
        foreach (var t in threads) await BroadcastThread(t);
    }

    public async Task RunnerDisconnected(long agentId, string conn)
    {
        if (!_runners.Remove(agentId, conn)) return;
        _store.Append(new[] { new NewEvent($"agent-{agentId}", "RunnerDisconnected", new { agentId }, agentId) });
        FailInFlight(agentId, "the runner went offline during this turn");
        await _rt.ToAll("bootstrap-changed");
        await BroadcastAgentThreads(agentId);
    }

    /// <summary>Tells a thread's viewers its agents' status changed (online, busy, queued). It isn't an event: it's the runner connection.</summary>
    public async Task BroadcastThread(long rootId)
    {
        object? payload; long ch;
        using (var c = _db.Open())
        {
            var p = Q.Post(c, rootId); if (p is null) return;
            ch = p.ChannelId; payload = _views.ThreadUpdated(c, rootId, null);
        }
        if (payload is not null) await _rt.ToChannel(ch, "thread-updated", payload);
    }

    public List<object> ThreadAgentStatus(long rootId) => _views.ThreadAgentStatus(rootId);

    // ---- turns that ended badly --------------------------------------------

    private void FailInFlight(long agentId, string why, long? onlyThread = null)
    {
        List<InFlight> stuck;
        using (var c = _db.Open())
            stuck = c.Query<InFlight>(@"SELECT o.thread_id, t.channel_id, o.turn, o.behalf, o.cause FROM open_turns o JOIN threads t ON t.root_id=o.thread_id
                WHERE o.agent_id=@agentId AND (@onlyThread IS NULL OR o.thread_id=@onlyThread)", new { agentId, onlyThread }).ToList();
        foreach (var s in stuck)
        {
            _turns.TryGetValue((s.ThreadId, agentId), out var st);
            lock (st?.Gate ?? new object())
            {
                var close = st is null ? null : CloseEvent(st);
                var turn = st?.Turn ?? s.Turn ?? NewTurn();
                _store.Append(ctx =>
                {
                    var evs = new List<NewEvent>();
                    if (close is not null) evs.Add(close);
                    evs.Add(new NewEvent($"thread-{s.ThreadId}", "TurnFailed", new { agentId, channelId = s.ChannelId, postId = ctx.NextId("posts"), reason = why, ended = true }, agentId, s.Behalf, turn, st?.StartedAt ?? s.Cause));
                    return evs;
                });
                if (st is not null) { Retire(st); _turns.TryRemove((s.ThreadId, agentId), out _); }
            }
        }
    }

    /// <summary>At startup: a turn that started and never ended was cut off by a crash or restart. Say so in its thread.</summary>
    public int RecoverInterruptedTurns()
    {
        var n = 0;
        _store.Append(ctx =>
        {
            n = 0;
            var evs = new List<NewEvent>();
            var open = ctx.Query<OpenTurn>(@"SELECT s.stream_id AS StreamId, s.correlation AS Turn, s.actor_id AS AgentId, s.on_behalf_of AS Behalf, s.position AS Position FROM events s
                WHERE s.type='TurnStarted' AND NOT EXISTS (SELECT 1 FROM events x WHERE x.stream_id=s.stream_id AND x.position>s.position AND x.correlation=s.correlation
                    AND (x.type IN ('TurnEnded','TurnInterrupted') OR (x.type='TurnFailed' AND json_extract(x.data,'$.ended')=1)))
                ORDER BY s.position");
            foreach (var t in open)
            {
                var root = long.Parse(t.StreamId[7..]);
                var channelId = ctx.Scalar<long?>("SELECT channel_id FROM threads WHERE root_id=@root", new { root });
                if (channelId is null) continue;                       // the channel was deleted
                var cut = ctx.Query<long>("SELECT id FROM posts WHERE thread_id=@root AND author_id=@a AND streaming=1", new { root, a = t.AgentId }).ToList();
                var reason = cut.Count > 0 ? "The server restarted while this answer was being written, so it was cut off." : "The server restarted during this turn.";
                evs.Add(new NewEvent(t.StreamId, "TurnInterrupted", new { agentId = t.AgentId, channelId, postId = ctx.NextId("posts"), reason, finalizedPostIds = cut },
                    t.AgentId, t.Behalf, t.Turn, t.Position));
                n++;
            }
            return evs;
        });
        return n;
    }
    private sealed class OpenTurn { public string StreamId { get; set; } = ""; public string? Turn { get; set; } public long AgentId { get; set; } public long? Behalf { get; set; } public long Position { get; set; } }

    /// <summary>An agent was removed: its turns in flight end, so recovery doesn't find them open later.</summary>
    public void AbandonAgent(long agentId, string reason)
    {
        _store.Append(ctx =>
        {
            var evs = new List<NewEvent>();
            foreach (var s in ctx.Query<InFlight>("SELECT o.thread_id, 0 AS channel_id, o.turn, o.behalf, o.cause FROM open_turns o WHERE o.agent_id=@agentId", new { agentId }))
                evs.Add(new NewEvent($"thread-{s.ThreadId}", "TurnInterrupted", new { agentId, reason }, agentId, s.Behalf, s.Turn ?? NewTurn(), s.Cause));
            return evs;
        });
        foreach (var k in _turns.Keys.Where(k => k.Item2 == agentId).ToList())
            if (_turns.TryRemove(k, out var st)) lock (st.Gate) Retire(st);
    }

    // ---- runner → server -------------------------------------------------

    /// <summary>The turn a runner may speak in for its agent: one the server started for a message it delivered to this agent in this thread, and
    /// that hasn't ended. Null: there is none, so whatever the runner sends for the thread is refused (it may not post, ask or end a turn there).</summary>
    private TurnState? OpenTurnOf(long threadId, long agentId)
    {
        if (_turns.TryGetValue((threadId, agentId), out var existing)) return existing.Closed ? null : existing;
        using var c = _db.Open();
        var d = c.QueryFirstOrDefault<InFlight>(@"SELECT o.thread_id, t.channel_id, o.turn, o.behalf, o.cause FROM open_turns o JOIN threads t ON t.root_id=o.thread_id
            WHERE o.thread_id=@threadId AND o.agent_id=@agentId", new { threadId, agentId });
        if (d is null) return null;
        return _turns.GetOrAdd((threadId, agentId), _ => new TurnState { ThreadId = threadId, AgentId = agentId, ChannelId = d.ChannelId, Turn = d.Turn ?? NewTurn(), Behalf = d.Behalf, StartedAt = d.Cause });
    }

    private NewEvent Ev(TurnState st, string type, object data) => new($"thread-{st.ThreadId}", type, data, st.AgentId, st.Behalf, st.Turn, st.StartedAt);

    /// <summary>The event that ends the text run being written (the last segment), or null if none is open. Apply with <see cref="Retire"/> or <see cref="RunClosed"/>.</summary>
    private NewEvent? CloseEvent(TurnState st) => st.PostId is null ? null
        : Ev(st, "AgentReplied", new { postId = st.PostId, channelId = st.ChannelId, text = st.Pending.ToString(), segment = st.Segment, complete = true });

    private void RunClosed(TurnState st)
    {
        st.PostId = null; st.Pending.Clear(); st.Segment = 0; st.RunLen = 0;
        st.Timer?.Dispose(); st.Timer = null;
    }
    private void Retire(TurnState st) { RunClosed(st); st.Closed = true; }

    private void FlushLocked(TurnState st)
    {
        if (st.PostId is null || st.Pending.Length == 0 || st.Closed) return;
        _store.Append(new[] { Ev(st, "AgentReplied", new { postId = st.PostId, channelId = st.ChannelId, text = st.Pending.ToString(), segment = st.Segment, complete = false }) });
        st.Pending.Clear(); st.Segment++; st.LastFlush = Environment.TickCount64;
    }

    private void ArmFlush(TurnState st)
    {
        if (st.Timer is not null) return;
        var wait = (int)Math.Max(0, st.LastFlush + FlushIntervalMs - Environment.TickCount64);
        st.Timer = new Timer(_ => { lock (st.Gate) { st.Timer?.Dispose(); st.Timer = null; FlushLocked(st); } }, null, wait, Timeout.Infinite);
    }

    /// <summary>What the runner streamed for the agent's open turn in the thread. False: the agent has no open turn there, and nothing is stored.</summary>
    public async Task<bool> OnStream(long agentId, StreamEvent e)
    {
        var st = OpenTurnOf(e.ThreadId, agentId);
        if (st is null) return false;
        switch (e.Kind)
        {
            case StreamKinds.Text when !string.IsNullOrEmpty(e.Text):
                lock (st.Gate)
                {
                    var offset = st.RunLen;
                    st.Said.Append(e.Text); st.RunLen += e.Text.Length;
                    if (st.PostId is null)
                    {
                        // the first words are stored at once, so the post exists for everyone who catches up
                        long pid = 0;
                        _store.Append(ctx => { pid = ctx.NextId("posts"); return new[] { Ev(st, "AgentReplied", new { postId = pid, channelId = st.ChannelId, text = e.Text, segment = 0, complete = false }) }; });
                        st.PostId = pid; st.Segment = 1; st.LastFlush = Environment.TickCount64;
                    }
                    else
                    {
                        st.Pending.Append(e.Text);
                        _live.Delta(st.ChannelId, new { id = st.PostId, threadId = e.ThreadId, text = e.Text, offset });       // live only: deltas aren't stored
                        if (Environment.TickCount64 - st.LastFlush >= FlushIntervalMs) FlushLocked(st); else ArmFlush(st);
                    }
                }
                break;
            // a memory tool's call (cowork_remember, cowork_forget) is kept out of the thread's rows, the audit and the events: what it says, or even
            // that a person's memory was saved, is theirs alone. A project's save shows as its card instead.
            case StreamKinds.ToolStart when MemoryTools.Names(e.Title):
                if (e.ToolId is not null) lock (st.Gate) st.MemoryTools.Add(e.ToolId);
                break;
            case StreamKinds.ToolEnd or StreamKinds.ToolUpdate when e.ToolId is not null && (st.MemoryTools.Contains(e.ToolId) || MemoryTools.Names(e.Title)):
                // a row that started as something else ("execute") and turned out to be a memory call keeps its first title, and no output
                lock (st.Gate) st.MemoryTools.Add(e.ToolId);
                if (e.Kind == StreamKinds.ToolEnd && st.Tools.TryGetValue(e.ToolId, out var row))
                    lock (st.Gate) _store.Append(new[] { Ev(st, "ToolCallFinished", new { postId = row, toolId = e.ToolId, status = e.Status ?? "completed" }) });
                break;
            case StreamKinds.ToolStart:
                lock (st.Gate)
                {
                    var close = CloseEvent(st);
                    long pid = 0;
                    _store.Append(ctx =>
                    {
                        pid = ctx.NextId("posts");
                        var evs = new List<NewEvent>();
                        if (close is not null) evs.Add(close);
                        evs.Add(Ev(st, "ToolCallStarted", new { postId = pid, channelId = st.ChannelId, toolId = e.ToolId, title = e.Title ?? "tool", toolKind = e.ToolKind, status = e.Status ?? "running" }));
                        return evs;
                    });
                    RunClosed(st);
                    if (e.ToolId is not null) st.Tools[e.ToolId] = pid;
                }
                break;
            case StreamKinds.ToolEnd or StreamKinds.ToolUpdate when e.ToolId is not null && st.Tools.TryGetValue(e.ToolId, out var tp):
                lock (st.Gate)
                {
                    if (e.Kind == StreamKinds.ToolUpdate)
                        _store.Append(new[] { Ev(st, "ToolCallDetailed", new { postId = tp, toolId = e.ToolId, title = e.Title }) });
                    else
                    {
                        string? output = null; var truncated = false;
                        if ((RecordsOutput(agentId) || e.ToolId == "cowork-setup") && e.Output is not null) (output, truncated) = Cap(e.Output);       // a sandbox's setup always keeps its output
                        _store.Append(new[] { Ev(st, "ToolCallFinished", new { postId = tp, toolId = e.ToolId, status = e.Status ?? "completed", title = e.Title, outputBytes = e.OutputBytes, outputSha256 = e.OutputSha256, output, outputTruncated = truncated }) });
                    }
                }
                break;
            case StreamKinds.Workspace:
                // the runner says where it prepared the thread's work: a worktree on its own branch, a folder, a scratch folder or the agent's own folder
                lock (st.Gate)
                {
                    string? host; var sandboxed = false;
                    using (var c = _db.Open())
                    {
                        host = c.ExecuteScalar<string?>("SELECT runner_host FROM agents WHERE member_id=@agentId", new { agentId });
                        if (c.ExecuteScalar<string?>("SELECT p.name FROM sandboxes s JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@t AND s.agent_id=@agentId", new { t = e.ThreadId, agentId }) is { } pool)
                        { host = pool; sandboxed = true; }      // a team agent's sandbox: the place is in a container on the pool
                    }
                    _store.Append(new[] { Ev(st, "ThreadWorkspaceReady", new { agentId, workspaceId = e.WorkspaceId, place = e.Status, branch = e.Title, location = e.Text, host, sandboxed }) });
                }
                break;
            case StreamKinds.Error:
                // the harness repeating the gateway's budget stop ("Internal error: Reached this thread's cap…") adds nothing: the thread said it once
                using (var c = _db.Open())
                    if (c.Query<string>("SELECT json_extract(data,'$.text') FROM events WHERE stream_id=@s AND type='BudgetReached' AND correlation=@turn", new { s = $"thread-{e.ThreadId}", turn = st.Turn })
                        .Any(t => (e.Text ?? "").Contains(t))) break;
                lock (st.Gate)
                {
                    var close = CloseEvent(st);
                    _store.Append(ctx =>
                    {
                        var evs = new List<NewEvent>();
                        if (close is not null) evs.Add(close);
                        evs.Add(Ev(st, "TurnFailed", new { agentId, channelId = st.ChannelId, postId = ctx.NextId("posts"), reason = e.Text ?? "something went wrong", ended = false }));
                        return evs;
                    });
                    RunClosed(st);
                }
                break;
            case StreamKinds.TurnEnded:
                string said; long endedAt;
                lock (st.Gate)
                {
                    var close = CloseEvent(st);
                    var evs = new List<NewEvent>(); if (close is not null) evs.Add(close);
                    evs.Add(Ev(st, "TurnEnded", new { agentId }));
                    endedAt = _store.Append(evs)[^1].Position;
                    said = st.Said.ToString();
                    Retire(st); _turns.TryRemove(new KeyValuePair<(long, long), TurnState>((e.ThreadId, agentId), st));
                }
                await RouteAgentMentions(e.ThreadId, agentId, st.ChannelId, said, st.Behalf, endedAt, st.Turn);
                await _delivery.SendPrompts(agentId);
                break;
        }
        return true;
    }

    private bool RecordsOutput(long agentId)
    {
        using var c = _db.Open();
        return c.ExecuteScalar<int>("SELECT record_tool_output FROM agents WHERE member_id=@agentId", new { agentId }) == 1;
    }

    /// <summary>At most 64 kB of a tool's output, cut on a character boundary.</summary>
    public static (string Text, bool Truncated) Cap(string s)
    {
        if (Encoding.UTF8.GetByteCount(s) <= MaxToolOutputBytes) return (s, false);
        var n = 0; var sb = new StringBuilder();
        foreach (var r in s.EnumerateRunes())
        {
            n += r.Utf8SequenceLength;
            if (n > MaxToolOutputBytes) break;
            sb.Append(r.ToString());
        }
        return (sb.ToString(), true);
    }

    /// <summary>An agent that @mentions another agent in a thread goes through the mention policy, on behalf of whoever its turn was for: an agent in
    /// the channel is given the work, and its task takes what the agent said in turn <paramref name="turn"/> while there have been fewer than 3
    /// agent turns in a row without a person (AGENTS.md rule 6, decided by Take reply).</summary>
    private async Task RouteAgentMentions(long threadId, long agentId, long channelId, string said, long? behalf, long cause, string turn)
    {
        if (string.IsNullOrWhiteSpace(said) || !Mentions(said).Any()) return;
        var pump = new List<long>();
        await _lock.WaitAsync();
        try
        {
            _store.Append(ctx =>
            {
                var batch = new Batch();
                var channel = ctx.Query<ChannelRow>("SELECT * FROM channels WHERE id=@channelId", new { channelId }).First();
                var lastPost = ctx.Scalar<long?>("SELECT MAX(id) FROM posts WHERE thread_id=@threadId AND author_id=@agentId AND kind='text' AND deleted=0", new { threadId, agentId }) ?? 0;
                var unreachable = new List<(MemberRow Agent, string Reason, string Reply)>();
                var (_, prompted) = MentionPolicy(ctx, batch, channel, threadId, lastPost, Mentions(said).ToArray(), agentId, behalf, new WorkCause(cause), null, unreachable,
                    byAgent: agentId, saidIn: turn);
                pump.Clear(); pump.AddRange(prompted);
                foreach (var (a, reason, reply) in unreachable)
                    batch.Add(new NewEvent($"thread-{threadId}", "MentionUnreachable", new
                    {
                        agentId = a.Id, ownerId = a.OwnerId, channelId, projectId = channel.ProjectId, postId = ctx.NextId("posts"), askedIn = lastPost, reason, reply, askedBy = agentId,
                    }, a.Id, behalf, Causation: cause));
                return batch.Events;
            });
        }
        finally { _lock.Release(); }
        foreach (var a in pump) await _delivery.SendPrompts(a);
    }

    /// <summary>The runner asks permission during the agent's open turn; only whoever answers gets buttons (the client decides what to show from
    /// ownerId). False: the agent has no open turn in the thread, and no one is asked.</summary>
    public bool OnPermission(long agentId, PermissionRequestMsg r)
    {
        var st = OpenTurnOf(r.ThreadId, agentId);
        if (st is null) return false;
        lock (st.Gate)
            _store.Append(ctx =>
            {
                var owner = ctx.Scalar<long>("SELECT owner_id FROM agents WHERE member_id=@agentId", new { agentId });
                var (answerer, leads) = Answerers(ctx, agentId, r.ThreadId, owner);
                return new[] { Ev(st, "PermissionRequested", new { postId = ctx.NextId("posts"), channelId = st.ChannelId, requestId = r.RequestId, agentId, ownerId = answerer, agentOwnerId = owner,
                    leadIds = leads, leadAfter = leads.Length == 0 ? (long?)null : Db.Now() + (answerer == 0 ? 0 : LeadAfterMs), title = r.Title, options = r.Options }) };
            });
        return true;
    }

    /// <summary>A 🛑 from whoever answers for the agent (Signals): its open asks in the thread are answered "cancelled" and its runner (or the
    /// thread's sandbox) is told to stop the turn. A runner that isn't connected misses it; the turn then ends when it ends.</summary>
    public async Task StopTurn(Signals.StopRequest stop)
    {
        string? conn;
        using (var c = _db.Open()) conn = Q.Member(c, stop.AgentId) is { } agent ? ConnectionFor(agent, stop.ThreadId) : null;
        if (conn is null) return;
        foreach (var requestId in stop.RequestIds) await _runnerHub.Clients.Client(conn).SendAsync("PermissionAnswer", new PermissionAnswerMsg(requestId, null));
        await _runnerHub.Clients.Client(conn).SendAsync("StopTurn", new StopTurn(stop.ThreadId));
    }

    /// <summary>How long the person who started a team agent's thread has to answer before the project's leads may (decision 7).</summary>
    public static long LeadAfterMs = 30 * 60_000;

    /// <summary>Who answers an agent's asks: a personal agent's owner; a team agent's in a project, whoever started the thread, and its leads as a fallback;
    /// in a thread the project's library started (a filing round), no one person (0): the leads, at once.</summary>
    internal static (long Answerer, long[] Leads) Answerers(IDecisionContext ctx, long agentId, long threadId, long owner)
    {
        if (ctx.Scalar<string?>("SELECT placement FROM agents WHERE member_id=@agentId", new { agentId }) != "pool") return (owner, Array.Empty<long>());
        var started = ctx.Scalar<long?>("SELECT started_by FROM threads WHERE root_id=@threadId", new { threadId }) ?? owner;
        var leads = ctx.Query<long>(@"SELECT pm.member_id FROM project_members pm JOIN channels ch ON ch.project_id=pm.project_id JOIN threads t ON t.channel_id=ch.id
            WHERE t.root_id=@threadId AND pm.role='lead' AND pm.member_id<>@started ORDER BY pm.member_id", new { threadId, started }).ToArray();
        // a thread the project's library started (a filing round, Library): no one person started it, so nobody answers first: the leads do, at once
        if (ctx.Scalar<string?>("SELECT kind FROM members WHERE id=@started", new { started }) == "library") return (0, leads);
        return (started, leads);
    }

    /// <summary>The owner's answer to an ask card. Returns false if the caller may not answer.</summary>
    public async Task<(bool ok, string? error)> Answer(long postId, long callerId, string? optionId)
    {
        string? error = null; string requestId = ""; long agentId = 0; string? egress = null, scope = null, about = null; long? sandboxId = null;
        _store.Append(ctx =>
        {
            error = null; egress = null; scope = null; sandboxId = null; about = null;
            var p = ctx.Query<PostRow>("SELECT * FROM posts WHERE id=@postId", new { postId }).FirstOrDefault();
            if (p is null || p.Kind != "ask" || p.Meta is null) { error = "not found"; return Array.Empty<NewEvent>(); }
            var meta = System.Text.Json.Nodes.JsonNode.Parse(p.Meta)!.AsObject();
            var lead = meta["leadIds"] is System.Text.Json.Nodes.JsonArray ls && ls.Any(l => (long?)l == callerId) && (long?)meta["leadAfter"] <= Db.Now();
            if ((long)meta["ownerId"]! != callerId && !lead) { error = "forbidden"; return Array.Empty<NewEvent>(); }
            if ((string?)meta["status"] != "pending") { error = "already answered"; return Array.Empty<NewEvent>(); }
            var canSee = ctx.Scalar<int>("SELECT COUNT(*) FROM channels ch WHERE ch.id=@ch AND " + Access.SeesChannel, new { ch = p.ChannelId, m = callerId });
            if (canSee == 0) { error = "forbidden"; return Array.Empty<NewEvent>(); }
            agentId = (long)meta["agentId"]!; requestId = (string)meta["requestId"]!;
            if (meta["egress"] is JsonValue eg && eg.GetValue<bool>())
            {
                // a host the sandbox's proxy refused: allow it once or for the thread (the agent is told it may try again), or not
                egress = (string?)meta["host"]; sandboxId = (long?)meta["sandboxId"];
                var reqE = ctx.Query<(long Position, string? Correlation, long? Behalf)>(
                    "SELECT position, correlation, on_behalf_of FROM events WHERE stream_id=@s AND type='EgressRefused' AND json_extract(data,'$.postId')=@postId", new { s = $"thread-{p.ThreadId}", postId }).FirstOrDefault();
                var stream = $"thread-{p.ThreadId}";
                if (optionId is "once" or "thread")
                {
                    scope = optionId;
                    var who = ctx.Scalar<string>("SELECT display_name FROM members WHERE id=@callerId", new { callerId });
                    var text = $"<cowork-system thread=\"{p.ThreadId}\">{who} allowed {egress} {(optionId == "once" ? "once" : "for this thread")}. Try again.</cowork-system>";
                    return new[]
                    {
                        new NewEvent(stream, "EgressAllowed", new { postId, host = egress, scope = optionId, agentId, sandboxId }, callerId, reqE.Behalf, reqE.Correlation, reqE.Position == 0 ? null : reqE.Position),
                        new NewEvent(stream, "MessageDelivered", new { agentId, postId, chained = false, system = true, text }, null, reqE.Behalf ?? callerId, NewTurn(), CausedByIndex: 0),
                    };
                }
                return new[] { new NewEvent(stream, "EgressDenied", new { postId, host = egress, agentId, sandboxId }, callerId, reqE.Behalf, reqE.Correlation, reqE.Position == 0 ? null : reqE.Position) };
            }
            var req = ctx.Query<(long Position, string? Correlation, long? Behalf)>(
                "SELECT position, correlation, on_behalf_of FROM events WHERE stream_id=@s AND type='PermissionRequested' AND json_extract(data,'$.postId')=@postId", new { s = $"thread-{p.ThreadId}", postId }).FirstOrDefault();
            if ((string?)meta["about"] is { } asker)
            {
                // an ask another context opened (the Ask contract): its answer goes back to that context through these events, not to a runner.
                // An option for leads only (Allow for the project) is a lead's to choose; a reject option is a denial.
                about = asker;
                var chosen = (meta["options"] as JsonArray)?.FirstOrDefault(o => (string?)o?["id"] == optionId);
                if (optionId is not null && chosen is null) { error = "no such option"; return Array.Empty<NewEvent>(); }
                if (optionId is not null && optionId == (string?)meta["leadsOnly"] && !(meta["projectLeadIds"] is JsonArray pl && pl.Any(l => (long?)l == callerId)))
                { error = "forbidden"; return Array.Empty<NewEvent>(); }
                if (((string?)chosen?["kind"])?.StartsWith("reject") == true)
                    return new[] { new NewEvent($"thread-{p.ThreadId}", "PermissionDenied", new { postId, requestId, agentId, optionId = (string?)null }, callerId, req.Behalf, req.Correlation, req.Position == 0 ? null : req.Position) };
            }
            return new[] { new NewEvent($"thread-{p.ThreadId}", optionId is null ? "PermissionDenied" : "PermissionGranted", new { postId, requestId, agentId, optionId }, callerId, req.Behalf, req.Correlation, req.Position == 0 ? null : req.Position) };
        });
        if (error is not null) return (false, error);
        if (about is not null) return (true, null);
        if (egress is not null)
        {
            if (scope is not null && sandboxId is { } sb) { await _sandboxes.AllowEgress(sb, egress, scope == "once"); await _delivery.SendPrompts(agentId); }
            return (true, null);
        }
        string? conn;
        using (var c = _db.Open())
        {
            var agent = Q.Member(c, agentId);
            var thread = c.ExecuteScalar<long>("SELECT thread_id FROM posts WHERE id=@postId", new { postId });
            conn = agent is null ? null : ConnectionFor(agent, thread);
        }
        if (conn is not null)
            await _runnerHub.Clients.Client(conn).SendAsync("PermissionAnswer", new PermissionAnswerMsg(requestId, optionId));
        return (true, null);
    }
}
