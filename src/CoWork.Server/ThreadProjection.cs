using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The inline projection of the thread stream: keeps `posts`, `threads`, `thread_agents`, `open_turns` and a runner's position (what the app
/// reads) in step with the events, in the transaction that appended them. A post's `position` is the last event that changed it.
/// </summary>
public sealed class ThreadProjection : IInlineProjection
{
    /// <summary>The thread an event is about: its stream's, for a thread's stream (thread-{root}) or a task's (task-{thread}-{agent}); else 0.</summary>
    public static long ThreadOf(StoredEvent e) =>
        e.StreamId.StartsWith("thread-") ? long.Parse(e.StreamId[7..])
        : e.StreamId.StartsWith("task-") ? long.Parse(e.StreamId[5..e.StreamId.IndexOf('-', 5)]) : 0;

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "MessagePosted":
            {
                var thread = e.LongOrNull("threadId");
                // a reply about an artifact (written under the canvas) quotes it and its version
                var metaNode = e.Data.TryGetProperty("quote", out var q) && q.ValueKind == JsonValueKind.Object ? new JsonObject { ["quote"] = JsonNode.Parse(q.GetRawText()) }
                    // a service's post (Identity): what its token said about the job, shown after its name ("from deploy.yml on main")
                    : e.Data.TryGetProperty("service", out var svc) && svc.ValueKind == JsonValueKind.Object ? new JsonObject { ["service"] = JsonNode.Parse(svc.GetRawText()) }
                    // an automation's post (Automations): which automation, its run, who answers for it, and the agent it gave the work to
                    : e.Data.TryGetProperty("automation", out var auto) && auto.ValueKind == JsonValueKind.Object ? new JsonObject { ["automation"] = JsonNode.Parse(auto.GetRawText()) } : null;
                // a form's answers (Automations): the post shows them as the form's questions and answers
                if (e.Data.TryGetProperty("form", out var filled) && filled.ValueKind == JsonValueKind.Object) (metaNode ??= new JsonObject())["form"] = JsonNode.Parse(filled.GetRawText());
                // an agent's answer an automation's run posted (Automations): "via Friday digest"
                if (e.Data.TryGetProperty("via", out var via) && via.ValueKind == JsonValueKind.Object) (metaNode ??= new JsonObject())["via"] = JsonNode.Parse(via.GetRawText());
                // a filing round's opening (Library): whom it files for and what waits
                if (e.Data.TryGetProperty("filingRound", out var round) && round.ValueKind == JsonValueKind.Object) (metaNode ??= new JsonObject())["filingRound"] = JsonNode.Parse(round.GetRawText());
                // a side conversation's first message (Conversation): the thread, and the post in it, it is about
                if (e.Data.TryGetProperty("about", out var about) && about.ValueKind == JsonValueKind.Object) (metaNode ??= new JsonObject())["about"] = JsonNode.Parse(about.GetRawText());
                // files sent with it (slice 10): the post shows them, to download
                if (e.Data.TryGetProperty("files", out var fs) && fs.ValueKind == JsonValueKind.Array && fs.GetArrayLength() > 0) (metaNode ??= new JsonObject())["files"] = JsonNode.Parse(fs.GetRawText());
                var meta = metaNode?.ToJsonString();
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position, client_id) VALUES (@id,@ch,@t,@by,@body,'text',@meta,@at,@pos,@client)",
                    new { id = e.Long("postId"), ch = e.Long("channelId"), t = thread, by = e.ActorId, body = e.Str("body"), meta, at = e.OccurredAt, pos = e.Position, client = e.Str("clientId") });
                if (thread is not null) Restore(x, thread.Value);
                if (thread is not null && !e.Data.TryGetProperty("run", out _) && !(e.Data.TryGetProperty("automation", out var byAutomation) && byAutomation.ValueKind == JsonValueKind.Object)) x.Execute("UPDATE threads SET agent_chain=@chain WHERE root_id=@thread", new { thread, chain = e.LongOrNull("agentChain") ?? 0 });      // a person spoke: the agent-to-agent count starts again (an imported thread says where it stood)
                break;
            }
            // a reaction on a post (an agent's 👀 too): the post changed, so its position moves on and browsers get it again
            case "ReactionAdded":
                x.Execute("INSERT OR IGNORE INTO reactions(post_id, member_id, emoji, created_at) VALUES (@p,@m,@emoji,@at)",
                    new { p = e.Long("postId"), m = e.ActorId, emoji = e.Str("emoji"), at = e.OccurredAt });
                x.Execute("UPDATE posts SET position=@pos WHERE id=@p", new { p = e.Long("postId"), pos = e.Position });
                break;
            case "ReactionRemoved":
                x.Execute("DELETE FROM reactions WHERE post_id=@p AND member_id=@m AND emoji=@emoji", new { p = e.Long("postId"), m = e.ActorId, emoji = e.Str("emoji") });
                x.Execute("UPDATE posts SET position=@pos WHERE id=@p", new { p = e.Long("postId"), pos = e.Position });
                break;
            // a canvas's card in its thread, from Artifacts' CanvasOpened (with the post id Open canvas gave it); its version follows the canvas
            case "CanvasOpened" when e.LongOrNull("postId") is { } card:
            {
                var t = e.Long("threadId");
                Restore(x, t);
                var meta = new JsonObject { ["canvasId"] = e.Long("canvasId"), ["kind"] = e.Str("kind"), ["version"] = e.Version, ["status"] = "open", ["by"] = e.ActorId, ["at"] = e.OccurredAt };
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@card,@ch,@t,@a,@title,'canvas',@meta,@at,@pos)",
                    new { card, ch = e.Long("channelId"), t, a = e.ActorId, title = e.Str("title") ?? "", meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "CanvasStateChanged":
            case "CanvasClosed":
                if (CardOf(x, e.Long("canvasId")) is { } changed)
                    Meta(x, changed, e.Position, m => { m["version"] = e.Version; m["by"] = e.ActorId; m["byService"] = e.Str("service"); m["at"] = e.OccurredAt; if (e.Type == "CanvasClosed") m["status"] = "closed"; });
                break;
            // a document's named version: its card says the newest ("v2 · Ready for review")
            case "DocumentVersionNamed": case "WhiteboardVersionNamed":
                if (CardOf(x, e.Long("canvasId")) is { } named)
                    Meta(x, named, e.Position, m => { m["named"] = e.Long("number"); m["name"] = e.Str("name"); m["by"] = e.ActorId; m["at"] = e.OccurredAt; });
                break;
            case "ThreadStarted":
                x.Execute("INSERT OR IGNORE INTO threads(root_id, channel_id, started_by, agent_chain, slug, last_at, last_position, continues) VALUES (@r,@ch,@by,@chain,@slug,@at,@pos,@continues)",
                    new { r = e.Long("rootId"), ch = e.Long("channelId"), by = e.Long("startedBy"), chain = e.LongOrNull("agentChain") ?? 0, slug = e.Str("slug"), at = e.OccurredAt, pos = e.Position,
                          continues = e.LongOrNull("continues") });      // agentChain: only an imported thread starts with a count; continues: an archived thread it continues
                break;
            // a label on a thread (slice 11: a forum post's tags, key "tag")
            case "ThreadLabelled":
                x.Execute("INSERT OR IGNORE INTO thread_labels(thread_id, key, value, set_by, set_at) VALUES (@t,@k,@v,@by,@at)",
                    new { t = e.Long("threadId"), k = e.Str("key"), v = e.Str("value"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "ThreadUnlabelled":
                x.Execute("DELETE FROM thread_labels WHERE thread_id=@t AND key=@k AND value=@v", new { t = e.Long("threadId"), k = e.Str("key"), v = e.Str("value") });
                break;
            case "ThreadRenamed":
                Restore(x, ThreadOf(e));
                // whoever may post in the thread may name it; from then on its name is that, whatever it is resolved with
                x.Execute("UPDATE threads SET title=@title, titled_at=@at WHERE root_id=@t", new { title = e.Str("title"), at = e.OccurredAt, t = ThreadOf(e) });
                break;
            // a thread's end: it leaves the list for Archived and takes no more posts; everything it holds stays as it was
            case "ThreadArchived":
                x.Execute("UPDATE threads SET archived_at=@at, archived_by=@by, archived_why=@why, archived_after=@after WHERE root_id=@t",
                    new { at = e.OccurredAt, by = e.ActorId, why = e.Str("why"), after = e.LongOrNull("after"), t = ThreadOf(e) });
                break;
            // off the record (memory, slice 3): memory off for the thread, by whoever started it or a lead, or back on
            case "ThreadOffTheRecord":
                x.Execute("UPDATE threads SET off_record_at=@at, off_record_by=@by WHERE root_id=@t", new { at = e.OccurredAt, by = e.ActorId, t = ThreadOf(e) });
                break;
            case "ThreadOnTheRecord":
                x.Execute("UPDATE threads SET off_record_at=NULL, off_record_by=NULL WHERE root_id=@t", new { t = ThreadOf(e) });
                break;
            case "AgentJoinedThread":
                Restore(x, ThreadOf(e));
                x.Execute("INSERT OR IGNORE INTO thread_agents(thread_id, agent_id) VALUES (@t,@a)", new { t = ThreadOf(e), a = e.Long("agentId") });
                break;
            case "ThreadWorkspaceReady":
                // what the agent's runner made for this thread: a worktree on its own branch, a folder, a scratch folder or the agent's own folder
                x.Execute(@"UPDATE thread_agents SET workspace_id=@ws, place=@place, branch=@branch, location=@loc, host=@host, sandboxed=@sb WHERE thread_id=@t AND agent_id=@a",
                    new { ws = e.LongOrNull("workspaceId"), place = e.Str("place"), branch = e.Str("branch"), loc = e.Str("location"), host = e.Str("host"), sb = e.Bool("sandboxed") ? 1 : 0, t = ThreadOf(e), a = e.Long("agentId") });
                break;
            case "WorkRefused":
            case "MentionUnreachable":
            {
                // the agent's grant doesn't let this person give it work, or the mention can't reach it: only whoever asked is told, in a private
                // line (RefusalProjection), so nothing is written in the channel (decided 12 December 2026). Before that, a mention nobody took
                // opened a thread just for the notice: a thread that holds nothing, with no agent in it, was only that, and goes (an agent joining
                // it or a reply in it later brings it back, see Restore). A thread with a name holds that: a forum post's, which is a thread of its own
                // whoever answers it, stays.
                var t = e.StreamId.StartsWith("thread-") ? ThreadOf(e) : 0;       // a refusal in a task's stream never opened a thread
                if (t != 0 && e.Long("askedIn") == t
                    && x.Scalar<int>("SELECT COUNT(*) FROM thread_agents WHERE thread_id=@t", new { t }) == 0
                    && x.Scalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@t", new { t }) == 0)
                    x.Execute("DELETE FROM threads WHERE root_id=@t AND title IS NULL", new { t });
                break;
            }
            case "MessageDelivered":
                // queued work is this event itself: it stays queued until a turn starts for it (see Deliveries)
                if (e.Bool("chained")) x.Execute("UPDATE threads SET agent_chain=agent_chain+1 WHERE root_id=@t", new { t = ThreadOf(e) });
                break;
            case "TurnStarted":
            {
                var agent = e.Long("agentId");
                x.Execute("INSERT OR REPLACE INTO open_turns(thread_id, agent_id, turn, behalf, cause) VALUES (@t,@a,@turn,@behalf,@pos)",
                    new { t = ThreadOf(e), a = agent, turn = e.Correlation, behalf = e.OnBehalfOf, pos = e.Position });
                Deliveries.Advance(x, agent, e.Position, pullBackTo: null);
                break;
            }
            case "TurnEnded":
                x.Execute("DELETE FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = ThreadOf(e), a = e.Long("agentId") });
                break;
            case "TurnFailed":
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, created_at, position) VALUES (@id,@ch,@t,@a,@body,'notice',@at,@pos)",
                    new { id = e.Long("postId"), ch = e.Long("channelId"), t = ThreadOf(e), a = e.Long("agentId"), body = e.Str("reason"), at = e.OccurredAt, pos = e.Position });
                if (e.Bool("ended")) x.Execute("DELETE FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = ThreadOf(e), a = e.Long("agentId") });
                break;
            case "TurnInterrupted":
            {
                var t = ThreadOf(e); var a = e.Long("agentId");
                x.Execute("DELETE FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t, a });
                if (e.Bool("requeued"))           // the runner couldn't be reached: the message is queued again, so the runner's position goes back before it
                {
                    var delivered = e.Causation is { } started ? x.Scalar<long?>("SELECT causation FROM events WHERE position=@started", new { started }) : null;
                    Deliveries.Advance(x, a, e.Position, pullBackTo: delivered);
                }
                if (e.Data.TryGetProperty("finalizedPostIds", out var ids))
                    foreach (var id in ids.EnumerateArray())
                        x.Execute("UPDATE posts SET streaming=0, position=@pos WHERE id=@id", new { id = id.GetInt64(), pos = e.Position });
                if (e.LongOrNull("postId") is { } notice)
                    x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, created_at, position) VALUES (@id,@ch,@t,@a,@body,'notice',@at,@pos)",
                        new { id = notice, ch = e.Long("channelId"), t, a, body = e.Str("reason"), at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ToolCallStarted":
            {
                var meta = new JsonObject { ["toolId"] = e.Str("toolId"), ["title"] = e.Str("title"), ["toolKind"] = e.Str("toolKind"), ["status"] = e.Str("status") };
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@id,@ch,@t,@a,@title,'tool',@meta,@at,@pos)",
                    new { id = e.Long("postId"), ch = e.Long("channelId"), t = ThreadOf(e), a = e.ActorId, title = e.Str("title") ?? "tool", meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ToolCallDetailed":
            case "ToolCallFinished":
            {
                var id = e.Long("postId");
                var title = e.Str("title");
                Meta(x, id, e.Position, m =>
                {
                    if (e.Type == "ToolCallFinished") m["status"] = e.Str("status") ?? "completed";
                    // a sandbox's setup command shows what it printed (its end, at most 4,000 characters)
                    if (e.Type == "ToolCallFinished" && e.Str("toolId") == "cowork-setup" && e.Str("output") is { } output) m["output"] = output.Length > 4000 ? "…" + output[^4000..] : output;
                    if (!string.IsNullOrEmpty(title)) m["title"] = title;
                });
                if (!string.IsNullOrEmpty(title)) x.Execute("UPDATE posts SET body=@title WHERE id=@id", new { title, id });
                break;
            }
            case "AgentReplied":
            {
                var id = e.Long("postId"); var complete = e.Bool("complete");
                if (x.Scalar<int>("SELECT COUNT(*) FROM posts WHERE id=@id", new { id }) == 0)
                    x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, streaming, created_at, position, turn) VALUES (@id,@ch,@t,@a,@body,'text',@s,@at,@pos,@turn)",
                        new { id, ch = e.Long("channelId"), t = ThreadOf(e), a = e.ActorId, body = e.Str("text") ?? "", s = complete ? 0 : 1, at = e.OccurredAt, pos = e.Position, turn = e.Correlation });
                else
                    x.Execute("UPDATE posts SET body = body || @text, streaming=@s, position=@pos WHERE id=@id", new { text = e.Str("text") ?? "", s = complete ? 0 : 1, pos = e.Position, id });
                break;
            }
            case "PermissionRequested":
            {
                var meta = new JsonObject
                {
                    ["requestId"] = e.Str("requestId"), ["agentId"] = e.Long("agentId"), ["ownerId"] = e.Long("ownerId"), ["title"] = e.Str("title"),
                    ["options"] = JsonNode.Parse(e.Data.GetProperty("options").GetRawText()), ["status"] = "pending",
                };
                // a team agent's asks: whoever started the thread answers, and the project's leads may after a while
                if (e.Data.TryGetProperty("leadIds", out var leads) && leads.ValueKind == System.Text.Json.JsonValueKind.Array && leads.GetArrayLength() > 0)
                { meta["leadIds"] = JsonNode.Parse(leads.GetRawText()); meta["leadAfter"] = e.LongOrNull("leadAfter"); }
                if (e.LongOrNull("agentOwnerId") is { } agentOwner) meta["agentOwnerId"] = agentOwner;
                // an ask another context opened (the Ask contract): what it's about, why, what the card shows, and who alone may choose an option
                if (e.Str("about") is { } about)
                {
                    meta["about"] = about; meta["why"] = e.Str("why"); meta["leadsOnly"] = e.Str("leadsOnly");
                    foreach (var k in new[] { "projectLeadIds", "details" })
                        if (e.Data.TryGetProperty(k, out var v) && v.ValueKind != System.Text.Json.JsonValueKind.Null) meta[k] = JsonNode.Parse(v.GetRawText());
                }
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@id,@ch,@t,@a,@title,'ask',@meta,@at,@pos)",
                    new { id = e.Long("postId"), ch = e.Long("channelId"), t = ThreadOf(e), a = e.Long("agentId"), title = e.Str("title"), meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "MessageDeleted":
                x.Execute("UPDATE posts SET deleted=1, position=@pos WHERE id=@id", new { pos = e.Position, id = e.Long("postId") });
                break;
            // an edit: the post says the new words; its versions stay in the events (Edit history)
            case "MessageEdited":
                x.Execute("UPDATE posts SET body=@body, edited_at=@at, position=@pos WHERE id=@id", new { body = e.Str("body"), at = e.OccurredAt, pos = e.Position, id = e.Long("postId") });
                break;
            case "MessageRedacted":
                x.Execute("UPDATE posts SET body=@r, position=@pos WHERE id=@id", new { r = Redaction.Text, pos = e.Position, id = e.Long("postId") });
                Redaction.RewriteEvents(x, e.Long("postId"));
                break;
            case "PermissionGranted":
                Meta(x, e.Long("postId"), e.Position, m => { m["status"] = "answered"; m["answer"] = e.Str("optionId"); Answered(m, e); });
                break;
            case "PermissionDenied":
                Meta(x, e.Long("postId"), e.Position, m => { m["status"] = "denied"; m["answer"] = null; if (e.Bool("stopped")) m["stopped"] = true; Answered(m, e); });
                break;
            // Connections: a task's access ended with it; the thread says so, once, in a line (its card comes from AccessEnded's post id)
            case "AccessEnded" when e.LongOrNull("postId") is { } ended:
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@id,@ch,@t,@a,@body,'notice',@meta,@at,@pos)",
                    new { id = ended, ch = e.Long("channelId"), t = e.Long("threadId"), a = e.Long("agentId"), body = e.Str("text"), meta = new JsonObject { ["accessEnded"] = true }.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                break;
            // Connections: what an agent did in an outside tool, through the tool gateway, as a tool row ("Commented on LUM-142 in Linear · as
            // CoWork · asked by Rosa"); its row comes from OutsideToolCalled's post id
            case "OutsideToolCalled" when e.LongOrNull("postId") is { } called:
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@id,@ch,@t,@a,@body,'tool',@meta,@at,@pos)",
                    new { id = called, ch = e.Long("channelId"), t = e.Long("threadId"), a = e.Long("agentId"), body = e.Str("summary"),
                          meta = OutsideToolMeta(e).ToJsonString(),
                          at = e.OccurredAt, pos = e.Position });
                break;
        }
        if (Activity(e) is { } active)
            x.Execute("UPDATE threads SET last_at=MAX(COALESCE(last_at,0),@at), last_position=MAX(COALESCE(last_position,0),@pos) WHERE root_id=@active", new { at = e.OccurredAt, pos = e.Position, active });
    }

    /// <summary>A tool row for what an agent did in an outside tool: done or failed, through what, and what CoWork looked up first to place the call
    /// (a file's shared drive), for a line under the row; only when it looked something up, so older rows read as they always did.</summary>
    static JsonObject OutsideToolMeta(StoredEvent e)
    {
        var meta = new JsonObject { ["outside"] = true, ["status"] = e.Str("outcome") == "done" ? "completed" : "failed", ["via"] = e.Str("via"), ["tool"] = e.Str("tool") };
        if (e.Data.TryGetProperty("lookups", out var l) && l.ValueKind == System.Text.Json.JsonValueKind.Array && l.GetArrayLength() > 0) meta["lookups"] = JsonNode.Parse(l.GetRawText());
        return meta;
    }

    /// <summary>The thread something new appeared in (a reply, an answer, a tool row, an ask, a notice, a card, an outcome), or null. The channel
    /// list orders threads by it.</summary>
    public static long? Activity(StoredEvent e)
    {
        switch (e.Type)
        {
            case "MessagePosted": return e.LongOrNull("threadId");
            case "AgentReplied": return e.Long("segment") == 0 ? ThreadOf(e) : null;
            case "TurnInterrupted": return e.LongOrNull("postId") is null ? null : ThreadOf(e);
            case "ToolCallStarted": case "PermissionRequested": case "TurnFailed": case "ThreadResolved": case "ThreadReopened":
            case "SandboxRequested": case "EgressRefused": case "BudgetReached": case "ThreadBudgetRaised": case "ArtifactPublished":
                return ThreadOf(e) is var t and > 0 ? t : null;
            case "CanvasOpened": case "OutsideToolCalled": return e.LongOrNull("postId") is null ? null : e.Long("threadId");
            default: return null;
        }
    }

    /// <summary>A thread an old refusal opened and that went with it (see WorkRefused) comes back once someone uses it: as its ThreadStarted made it.</summary>
    private static void Restore(ProjectionContext x, long t)
    {
        if (t == 0 || x.Scalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@t", new { t }) > 0) return;
        x.Execute(@"INSERT OR IGNORE INTO threads(root_id, channel_id, started_by, agent_chain, slug, last_at, last_position, continues)
            SELECT json_extract(data,'$.rootId'), json_extract(data,'$.channelId'), json_extract(data,'$.startedBy'), COALESCE(json_extract(data,'$.agentChain'), 0), json_extract(data,'$.slug'), occurred_at, position,
              json_extract(data,'$.continues')
            FROM events WHERE stream_id=@s AND type='ThreadStarted' ORDER BY position LIMIT 1", new { s = $"thread-{t}" });
    }

    /// <summary>An ask another context opened (the Ask contract) says who answered it and when; an agent's own asks keep the shape they had.</summary>
    static void Answered(JsonObject m, StoredEvent e)
    {
        if (m["about"] is null) return;
        m["answeredBy"] = e.ActorId; m["answeredAt"] = e.OccurredAt;
    }

    /// <summary>A canvas's card in its thread, if it has one.</summary>
    public static long? CardOf(ProjectionContext x, long canvasId) =>
        x.Scalar<long?>("SELECT id FROM posts WHERE kind='canvas' AND json_extract(meta,'$.canvasId')=@canvasId", new { canvasId });

    internal static void Meta(ProjectionContext x, long postId, long position, Action<JsonObject> change)
    {
        var old = x.Scalar<string>("SELECT meta FROM posts WHERE id=@postId", new { postId });
        var node = JsonNode.Parse(old ?? "{}")!.AsObject();
        change(node);
        x.Execute("UPDATE posts SET meta=@m, position=@position WHERE id=@postId", new { m = node.ToJsonString(), position, postId });
    }
}
