using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Draft replies (Conversation; side conversations, slice 5). In a side conversation, an agent may write a reply for the person's reply box in
/// the thread it's about, with cowork_draft_reply. The command Draft reply checks that this is a side conversation's turn and that its person
/// still sees the thread, and records ReplyDrafted in the person's own stream (person-{id}), never in the thread's: nothing reaches the thread
/// until the person sends it, as an ordinary post of theirs with no drafted-by mark. Every draft is kept, newest last; the person puts the one
/// they choose in their reply box ("Put it in my reply box"), which never replaces what they typed.
/// </summary>
public static class DraftReplies
{
    public const string Tool = "cowork_draft_reply";
    public const int MostChars = 8000;

    /// <summary>What a side conversation's harness is told up front, after CoWork's instructions. OpenCode 2.4.1 lists only the instructions to
    /// the model before it looks a tool up (code mode): in the live check (16 December 2026) researcher, asked for a reply, wrote it in its answer
    /// until the instructions named the tool.</summary>
    public const string Instructions =
        "This thread is a side conversation: a private conversation with one person about another thread, which nobody there sees. You never post in " +
        "that thread. When they ask for a reply, a message or an answer to send there, write it with cowork_draft_reply({ text }): it goes in their reply " +
        "box there, and they send it as themselves. Don't paste the reply into your answer; say in a line what you drafted.";

    public static JsonObject Definition() => new()
    {
        ["name"] = Tool,
        ["description"] = "Write a reply for the person you're talking with privately to send in the thread this side conversation is about. It goes in their " +
            "reply box there, never in the thread: they read it, may change it, and send it as themselves. You can't post in that thread from here.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["text"] = new JsonObject { ["type"] = "string", ["description"] = "The reply, in their voice, as they'd send it in the thread (Markdown)." } },
            ["required"] = new JsonArray("text"),
        },
    };

    /// <summary>The side conversation a thread is: the thread it's about and the person who started it (its root's author), or null when the
    /// thread isn't one. A side conversation's root is a message in a direct message that carries <c>about</c>.</summary>
    public static (long Thread, long Person)? SideConversationOf(SqliteConnection c, long rootId)
    {
        var root = c.QueryFirstOrDefault<(string? Meta, long AuthorId, string Kind)>(
            "SELECT p.meta, p.author_id, ch.kind FROM posts p JOIN channels ch ON ch.id=p.channel_id WHERE p.id=@rootId AND p.thread_id IS NULL AND p.deleted=0", new { rootId });
        if (root.Kind != "direct" || string.IsNullOrEmpty(root.Meta) || JsonNode.Parse(root.Meta)?["about"]?["threadId"] is not JsonValue v || !v.TryGetValue<long>(out var thread)) return null;
        return (thread, root.AuthorId);
    }

    /// <summary>Draft reply: the command cowork_draft_reply sends. Refused anywhere but a side conversation's turn, for a thread its person no
    /// longer sees or that is archived, and with no text.</summary>
    public static (string, bool, object) Draft(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        using var c = db.Open();
        if (SideConversationOf(c, who.ThreadId) is not { } side)
            return ($"{Tool} works only in a side conversation: a private conversation with someone about a thread. Here, answer in the thread.", true, new { sideConversation = false });
        var text = ((string?)args["text"])?.Trim() ?? "";
        if (text.Length == 0) return ("Write the reply first: the text they'd send in the thread.", true, new { });
        if (text.Length > MostChars) return ($"That's too long for a reply ({MostChars:N0} characters at most).", true, new { });
        var person = Q.Member(c, side.Person);
        var root = Q.Post(c, side.Thread);
        if (person is not { Kind: "person", Removed: false } || root is not { ThreadId: null } || !Access.CanSee(c, root.ChannelId, side.Person))
            return ($"{person?.DisplayName ?? "They"} can't see thread {side.Thread} any more, so there's nowhere to put a reply.", true, new { threadId = side.Thread });
        if (ThreadCommands.IsArchived(new ReadContext(c), side.Thread))
            return ($"Thread {side.Thread} is archived: nobody posts in it any more, so there's nowhere to put a reply.", true, new { threadId = side.Thread });
        var turn = c.ExecuteScalar<string?>("SELECT turn FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t = who.ThreadId, a = who.AgentId });
        var draftId = "draft-" + Guid.NewGuid().ToString("N")[..12];
        store.Append([new NewEvent($"person-{side.Person}", "ReplyDrafted",
            new { draftId, personId = side.Person, agentId = who.AgentId, threadId = side.Thread, sideThreadId = who.ThreadId, text }, who.AgentId, side.Person, turn)]);
        var channel = Q.Channel(c, root.ChannelId)!.Name;
        return ($"Drafted. It's a card in this conversation for {person.DisplayName}, who can put it in their reply box in thread {side.Thread} in #{channel}, change it and send it as themselves. Nothing was posted in the thread.",
            false, new { draftId, threadId = side.Thread });
    }

    /// <summary>A person's drafts for a thread: those for their reply box in it, or those drafted in it when it's their side conversation, oldest
    /// first. Each says the post its card sits under (the agent's last reply in the turn it was drafted in; none yet: after everything) and
    /// where it would go: the thread's title (as its header says it) and channel, and whether they can still reply there (they see it, and it isn't archived). A thread
    /// they no longer see is named by nothing.</summary>
    public static List<object> Of(SqliteConnection c, long person, long thread)
    {
        var rows = c.Query<(string Id, long AgentId, long ThreadId, long SideThreadId, string Text, long CreatedAt, long? PostId)>(@"
            SELECT d.id, d.agent_id, d.thread_id, d.side_thread_id, d.text, d.created_at,
                   (SELECT MAX(p.id) FROM posts p WHERE d.turn IS NOT NULL AND p.thread_id=d.side_thread_id AND p.turn=d.turn AND p.author_id=d.agent_id AND p.kind='text' AND p.deleted=0) AS post_id
            FROM reply_drafts d WHERE d.person_id=@person AND (d.thread_id=@thread OR d.side_thread_id=@thread) ORDER BY d.created_at, d.rowid", new { person, thread }).ToList();
        var where = rows.Select(d => d.ThreadId).Distinct().ToDictionary(t => t, t =>
        {
            var root = Q.Post(c, t);
            if (root is not { ThreadId: null } || !Access.CanSee(c, root.ChannelId, person)) return (Sees: false, ChannelId: (long?)null, Channel: (string?)null, Title: (string?)null, Archived: false);
            return (true, root.ChannelId, Q.Channel(c, root.ChannelId)?.Name, ThreadList.TitleFor(c, t) ?? ThreadList.AutoTitle(root.Body), ThreadCommands.IsArchived(new ReadContext(c), t));
        });
        return rows.Select(d =>
        {
            var w = where[d.ThreadId];
            return (object)new
            {
                id = d.Id, agentId = d.AgentId, threadId = d.ThreadId, sideThreadId = d.SideThreadId, text = d.Text, at = d.CreatedAt, postId = d.PostId,
                channelId = w.ChannelId, channel = w.Channel, threadTitle = w.Title, canReply = w.Sees && !w.Archived,
            };
        }).ToList();
    }

    /// <summary>Whoever a draft is for hears that their drafts changed (draft-reply on /hubs/app), and nobody else.</summary>
    public static void Notify(WebApplication app)
    {
        var rt = app.Services.GetRequiredService<Realtime>();
        app.Services.GetRequiredService<IEventStore>().Subscribe(batch =>
        {
            foreach (var e in batch.Where(e => e.Type == "ReplyDrafted"))
                _ = rt.ToPeople([e.Long("personId")], "draft-reply", new { threadId = e.Long("threadId"), sideThreadId = e.Long("sideThreadId"), draftId = e.Str("draftId") });
        });
    }
}

/// <summary>Draft replies, the view (Conversation; side conversations, slice 5), inline: every ReplyDrafted, by person and thread.</summary>
public sealed class DraftReplyProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        if (e.Type != "ReplyDrafted") return;
        x.Execute(@"INSERT OR REPLACE INTO reply_drafts(id, person_id, agent_id, thread_id, side_thread_id, turn, text, created_at)
            VALUES (@id,@p,@a,@t,@side,@turn,@text,@at)",
            new { id = e.Str("draftId"), p = e.Long("personId"), a = e.Long("agentId"), t = e.Long("threadId"), side = e.Long("sideThreadId"), turn = e.Correlation, text = e.Str("text"), at = e.OccurredAt });
    }
}
