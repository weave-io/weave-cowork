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
    public sealed record Beside(long ThreadId, long ChannelId, long AgentId, long? PostId, long LastAt, bool AgentInChannel, bool Personal);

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
            list.Add(new Beside(r.ThreadId, r.ChannelId, agent.Id, r.PostId, r.LastAt, inChannel, !agent.IsTeamAgent));
        }
        return list;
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
