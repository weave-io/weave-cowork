using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Side conversations by person and thread (Conversation; side conversations, slice 3): the view behind the thread pane's tabs ("researcher · only
/// you") and the Direct messages row's "about …" line. A side conversation is a thread in a person's direct message with an agent whose opening
/// message is about another thread: MessagePosted.about, which the thread projection keeps on the post (posts.meta.about). Only the person who
/// started it reads this view: nobody else, admins included, and not the thread's people.
/// </summary>
public static class SideConversations
{
    /// <summary>One side conversation as the thread pane shows it: its own thread in the direct message, the agent, the post it was started from (none:
    /// the whole thread), when it last moved, and what its banner says: whether the agent is in the thread's channel itself, and whether it's a
    /// personal agent (the thread's text goes to its owner's machine).</summary>
    /// <para>Slice 4: how many replies of the thread the agent hasn't read (none until it first reads it), and each time it read, for the side
    /// conversation's lines ("researcher read 3 new replies since it last read").</para></summary>
    public sealed record Beside(long ThreadId, long ChannelId, long AgentId, long? PostId, long LastAt, bool AgentInChannel, bool Personal, int? NewReplies, IReadOnlyList<Read> Reads);

    /// <summary>One time a side conversation's agent read the thread it's about: when, how many posts it hadn't read before, and whether it was its first.
    /// A class with setters: Dapper maps SQLite's integers to it, not to a positional record's int and bool.</summary>
    public sealed class Read { public long At { get; set; } public long AgentId { get; set; } public int Posts { get; set; } public bool First { get; set; } }

    /// <summary>The latest side conversation in one direct message, for its row under Direct messages: what it's about.</summary>
    public sealed record Latest(long ChannelId, long ThreadId, long AboutThreadId, string AboutTitle, long LastAt);

    // a class with setters, not a positional record: an expression column's type (json_extract) is whatever its first row holds, and NULL there
    // would not match a constructor's long
    sealed class Row { public long ThreadId { get; set; } public long ChannelId { get; set; } public long AboutThreadId { get; set; } public long? PostId { get; set; } public long LastAt { get; set; } }

    /// <summary>The direct messages' threads this person started about another thread: a direct message they're still in, with one agent.</summary>
    const string Mine = @"SELECT p.id AS ThreadId, p.channel_id AS ChannelId, json_extract(p.meta,'$.about.threadId') AS AboutThreadId,
          json_extract(p.meta,'$.about.postId') AS PostId, COALESCE(t.last_at, p.created_at) AS LastAt
        FROM posts p JOIN channels ch ON ch.id=p.channel_id AND ch.kind='direct'
        JOIN channel_members cm ON cm.channel_id=p.channel_id AND cm.member_id=@me
        LEFT JOIN threads t ON t.root_id=p.id
        WHERE p.author_id=@me AND p.thread_id IS NULL AND json_extract(p.meta,'$.about.threadId') IS NOT NULL";

    /// <summary>This person's side conversations about this thread, oldest first (the order their tabs open in).</summary>
    public static List<Beside> About(SqliteConnection c, long me, long threadId)
    {
        var rows = c.Query<Row>(Mine + " AND json_extract(p.meta,'$.about.threadId')=@threadId ORDER BY p.id", new { me, threadId }).ToList();
        var channelOfThread = c.ExecuteScalar<long>("SELECT channel_id FROM posts WHERE id=@threadId", new { threadId });
        var list = new List<Beside>();
        foreach (var r in rows)
        {
            if (AgentOf(c, r.ChannelId, me) is not { } agent) continue;
            var inChannel = c.ExecuteScalar<int>("SELECT COUNT(*) FROM channel_audience WHERE channel_id=@ch AND member_id=@a", new { ch = channelOfThread, a = agent.Id }) > 0;
            var reads = c.Query<Read>("SELECT read_at AS At, agent_id AS AgentId, posts AS Posts, first AS First FROM side_reads WHERE thread_id=@t ORDER BY id", new { t = r.ThreadId }).ToList();
            var upTo = c.ExecuteScalar<long?>(LastReadSql, new { side = r.ThreadId, agent = agent.Id });
            int? fresh = upTo is { } u ? c.ExecuteScalar<int>(NewRepliesSql, new { about = threadId, upTo = u }) : null;
            list.Add(new Beside(r.ThreadId, r.ChannelId, agent.Id, r.PostId, r.LastAt, inChannel, !agent.IsTeamAgent, fresh, reads));
        }
        return list;
    }

    /// <summary>The kinds of post cowork_read_channel reads in a thread, and so the ones that count as new replies.</summary>
    public const string ReadKinds = "('text','outcome','artifact','canvas')";

    /// <summary>The side conversation a thread is: the thread it's about and the person who started it, or null when it isn't one.</summary>
    public sealed record Side(long About, long Person);

    // a class with setters: json_extract's column is mapped from whatever SQLite holds, not a constructor's long
    sealed class SideRow { public long About { get; set; } public long Person { get; set; } }

    /// <summary>The side conversation <paramref name="threadId"/> is, or null for any other thread. A side conversation is a thread in a direct
    /// message whose opening message is about another thread (MessagePosted.about, set only by Talk privately, kept in posts.meta); the person who
    /// started it is that message's author. It stays one if that message is deleted, as its tab beside the thread does.</summary>
    public static Side? Of(IDecisionContext ctx, long threadId) =>
        ctx.Query<SideRow>(@"SELECT json_extract(p.meta,'$.about.threadId') AS About, p.author_id AS Person
            FROM posts p JOIN channels ch ON ch.id=p.channel_id AND ch.kind='direct'
            WHERE p.id=@threadId AND p.thread_id IS NULL AND json_extract(p.meta,'$.about.threadId') IS NOT NULL", new { threadId })
            .Select(r => new Side(r.About, r.Person)).FirstOrDefault();

    /// <inheritdoc cref="Of(IDecisionContext, long)"/>
    public static Side? Of(SqliteConnection c, long threadId) => Of(new ReadContext(c), threadId);

    /// <summary>The last post of the thread it's about that a side conversation's agent has read (lastRead); NULL until it first reads it.</summary>
    public const string LastReadSql = "SELECT up_to FROM side_reads WHERE thread_id=@side AND agent_id=@agent ORDER BY id DESC LIMIT 1";

    /// <summary>How many replies in thread @about came after post @upTo.</summary>
    public const string NewRepliesSql = "SELECT COUNT(*) FROM posts WHERE thread_id=@about AND id>@upTo AND kind IN " + ReadKinds;

    /// <summary>Read the thread a side conversation is about (slice 4): records how far the side conversation's agent has read, in the side conversation's own
    /// stream, so nothing reaches the read thread's live updates. Only a read that went further than the last one is a fact worth keeping.
    /// <paramref name="read"/> is the ids of the posts it was shown, oldest first.</summary>
    public static IReadOnlyList<NewEvent> ThreadReadByAgent(IDecisionContext ctx, long side, long agentId, long threadId, IReadOnlyList<long> read)
    {
        if (read.Count == 0 || Of(ctx, side)?.About != threadId) return [];
        var last = ctx.Scalar<long?>(LastReadSql, new { side, agent = agentId });
        var upTo = read[^1];
        if (last >= upTo) return [];
        var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@side AND agent_id=@agentId", new { side, agentId }).FirstOrDefault();
        return [new NewEvent($"thread-{side}", "ThreadReadByAgent", new { agentId, threadId, upTo, posts = read.Count(id => id > (last ?? 0)), first = last is null },
            agentId, turn.Behalf, turn.Turn)];
    }

    /// <summary>For each of this person's direct messages with an agent, the side conversation in it that moved last, about a thread they still see.</summary>
    public static List<Latest> LatestPerDirectMessage(SqliteConnection c, long me)
    {
        var rows = c.Query<Row>(Mine + " ORDER BY LastAt DESC, p.id DESC", new { me }).ToList();
        var list = new List<Latest>();
        foreach (var r in rows.DistinctBy(r => r.ChannelId))
        {
            if (Q.Post(c, r.AboutThreadId) is not { ThreadId: null } about || !Access.CanSee(c, about.ChannelId, me)) continue;
            // its title as the channel list says it; a post nobody has replied to yet has no thread row, so its first words
            list.Add(new Latest(r.ChannelId, r.ThreadId, about.Id, ThreadList.TitleFor(c, about.Id) ?? ThreadList.AutoTitle(about.Body), r.LastAt));
        }
        return list;
    }

    /// <summary>The one agent in a person's direct message, if it is a direct message between that person and one agent.</summary>
    static MemberRow? AgentOf(SqliteConnection c, long channelId, long me)
    {
        var others = c.Query<long>("SELECT member_id FROM channel_members WHERE channel_id=@channelId AND member_id<>@me", new { channelId, me }).ToList();
        return others.Count == 1 && Q.Member(c, others[0]) is { Kind: "agent" } agent ? agent : null;
    }
}

/// <summary>
/// What each side conversation read (Conversation; side conversations, slice 4), inline: from ThreadReadByAgent in a side conversation's own
/// stream, how far its agent has read the thread it's about. The wrap counts new-replies from the latest; the tabs beside the thread show how many
/// it hasn't read and a line for each read.
/// </summary>
public sealed class SideReadProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        if (e.Type != "ThreadReadByAgent") return;
        x.Execute(@"INSERT INTO side_reads(thread_id, agent_id, read_thread_id, up_to, posts, first, read_at) VALUES (@side,@agent,@thread,@upTo,@posts,@first,@at)",
            new { side = long.Parse(e.StreamId["thread-".Length..]), agent = e.Long("agentId"), thread = e.Long("threadId"), upTo = e.Long("upTo"), posts = e.Long("posts"),
                first = e.Bool("first") ? 1 : 0, at = e.OccurredAt });
    }
}
