using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Activity (Conversation; everyday conversation, slice 4): the one list that replaces the Mentions dialog. Mentions and requests keep their
/// own reads (/api/mentions, /api/requests); this adds what else needs a person or concerns them: the asks waiting for them (they answer for
/// the agent), replies they haven't read in threads they take part in, reactions others added to their posts, and their private lines still
/// waiting on someone. A view: nothing here is recorded, and reactions never count towards the badge.
/// </summary>
public static class Activity
{
    /// <summary>The asks waiting for <paramref name="me"/>: an agent's ask they answer (its owner, whoever started a team agent's thread, or a lead
    /// once that person has had their time), in a channel they see.</summary>
    public static List<object> AsksFor(SqliteConnection c, long me, long now)
    {
        var visible = Access.VisibleChannelIds(c, me).ToHashSet();
        return c.Query<PostRow>("SELECT * FROM posts WHERE kind='ask' AND deleted=0 AND json_extract(meta,'$.status')='pending' ORDER BY id DESC LIMIT 200")
            .Where(p => visible.Contains(p.ChannelId))
            .Select(p => (Post: p, Meta: JsonNode.Parse(p.Meta ?? "{}")!))
            .Where(x => (long?)x.Meta["ownerId"] == me || x.Meta["leadIds"] is JsonArray leads && leads.Any(l => (long?)l == me) && (long?)x.Meta["leadAfter"] <= now)
            .Select(x => (object)new
            {
                postId = x.Post.Id, threadId = x.Post.ThreadId, channelId = x.Post.ChannelId, channelName = Q.Channel(c, x.Post.ChannelId)?.Name,
                agentId = (long?)x.Meta["agentId"] ?? x.Post.AuthorId, title = x.Post.Body, at = x.Post.CreatedAt,
                threadTitle = x.Post.ThreadId is { } t ? ThreadList.TitleFor(c, t) : null,
                // a plain ask (a harness's permission request) is answered here; the others (a host, access, a canvas action) open in their thread
                options = x.Meta["about"] is null && x.Meta["egress"] is null ? x.Meta["options"] : null,
            }).ToList();
    }

    /// <summary>Unread replies by others in threads <paramref name="me"/> takes part in (started, or wrote in), newest first, each with its latest reply.</summary>
    public static List<object> RepliesFor(SqliteConnection c, long me)
    {
        var visible = Access.VisibleChannelIds(c, me).ToHashSet();
        return ThreadList.Unread(c, me)
            .Select(kv => (Thread: kv.Key, N: kv.Value, Root: Q.Post(c, kv.Key)))
            .Where(x => x.Root is not null && visible.Contains(x.Root.ChannelId)
                && c.ExecuteScalar<int>("SELECT COUNT(*) FROM threads WHERE root_id=@t AND started_by=@me", new { t = x.Thread, me }) + c.ExecuteScalar<int>(
                    "SELECT COUNT(*) FROM posts WHERE (thread_id=@t OR id=@t) AND author_id=@me AND deleted=0", new { t = x.Thread, me }) > 0)
            .Select(x => (x.Thread, x.N, x.Root, Latest: c.QueryFirstOrDefault<PostRow>(
                "SELECT * FROM posts WHERE thread_id=@t AND kind='text' AND deleted=0 AND author_id<>@me ORDER BY id DESC LIMIT 1", new { t = x.Thread, me })))
            .Where(x => x.Latest is not null)
            .OrderByDescending(x => x.Latest!.Id)
            .Select(x => (object)new
            {
                threadId = x.Thread, channelId = x.Root!.ChannelId, channelName = Q.Channel(c, x.Root.ChannelId)?.Name, threadTitle = ThreadList.TitleFor(c, x.Thread),
                unread = x.N, authorId = x.Latest!.AuthorId, excerpt = Excerpt(x.Latest.Body), at = x.Latest.CreatedAt, postId = x.Latest.Id,
            }).ToList();
    }

    /// <summary>Reactions others added to <paramref name="me"/>'s posts, grouped by post, the most recently reacted-to first.</summary>
    public static List<object> ReactionsFor(SqliteConnection c, long me)
    {
        var visible = Access.VisibleChannelIds(c, me).ToHashSet();
        var rows = c.Query<(long PostId, long ChannelId, long? ThreadId, string Body, long At)>(@"SELECT p.id, p.channel_id, p.thread_id, p.body, MAX(r.created_at)
            FROM reactions r JOIN posts p ON p.id=r.post_id WHERE p.author_id=@me AND r.member_id<>@me AND p.deleted=0
              AND NOT (r.emoji=@tookIt AND r.member_id IN (SELECT id FROM members WHERE kind='agent'))
            GROUP BY p.id ORDER BY MAX(r.created_at) DESC LIMIT 20", new { me, tookIt = Reactions.TookIt }).Where(r => visible.Contains(r.ChannelId)).ToList();
        var all = Reactions.Of(c, rows.Select(r => r.PostId));
        return rows.Select(r => (object)new
        {
            postId = r.PostId, channelId = r.ChannelId, threadId = r.ThreadId, channelName = Q.Channel(c, r.ChannelId)?.Name, excerpt = Excerpt(r.Body), at = r.At,
            // an agent's 👀 (it took the work) is shown on the post, not here
            reactions = (all.GetValueOrDefault(r.PostId) ?? []).Select(x => new Reactions.OnPost(x.Emoji, x.MemberIds.Where(m => m != me && !(x.Emoji == Reactions.TookIt && IsAgent(c, m))).ToList())).Where(x => x.MemberIds.Count > 0),
        }).ToList();
    }

    /// <summary><paramref name="me"/>'s private lines that wait on someone: an agent didn't take their mention, and whoever can fix it has been asked.</summary>
    public static List<object> WaitingOnOthers(SqliteConnection c, long me) =>
        c.Query<Refusals.Row>(@"SELECT r.position, r.reason, r.agent_id, r.asker_id, r.post_id, r.channel_id, r.project_id, r.occurred_at, r.fixed_by, r.fixed_at
            FROM refusals r JOIN posts p ON p.id = r.post_id AND p.deleted = 0
            WHERE r.asker_id=@me AND r.closed=0 AND r.fixed_at IS NULL AND r.reason <> 'runner' ORDER BY r.position DESC LIMIT 20", new { me })
            .Where(r => Access.CanSee(c, r.ChannelId, me))
            .Select(r => (object)new { id = r.Position, postId = r.PostId, channelId = r.ChannelId, channelName = Q.Channel(c, r.ChannelId)?.Name, agentId = r.AgentId, asked = Refusals.Asked(c, r), at = r.OccurredAt })
            .ToList();

    /// <summary>
    /// Runners that need updating for memory (Agents' memory, slice 4): a runner from before memory ignores <c>DeliverMessage.Memory</c>, so its
    /// harness sessions start without what agents remember. For <paramref name="me"/>: their personal agents whose runner last said such a version
    /// (or none), and, for an admin, team agents with a sandbox whose image's runner did, while it runs. Nothing while memory is off or paused.
    /// A view: nothing is recorded.
    /// </summary>
    public static List<object> RunnersToUpdate(SqliteConnection c, long me)
    {
        if (MemoryPolicy.ForServer(c).Mode != MemoryPolicy.On) return [];
        var list = c.Query<(long AgentId, string Handle, string? Host, string? Commit, long? Date, long? View)>(@"SELECT a.member_id, m.handle, a.runner_host, a.runner_commit, a.runner_commit_date, a.runner_workspace_view
            FROM agents a JOIN members m ON m.id=a.member_id WHERE a.owner_id=@me AND m.removed=0 AND a.last_seen IS NOT NULL", new { me })
            .Where(r => !RunnerVersions.TakesMemory(r.Commit, r.Date, (int?)r.View))
            .Select(r => (object)new { agentId = r.AgentId, handle = r.Handle, where = r.Host, sandbox = false, shortCommit = Short(r.Commit) }).ToList();
        if (Access.IsAdmin(c, me))
            list.AddRange(c.Query<(long AgentId, string Handle, string? Image, string? Commit, long? Date, long? View)>(@"SELECT s.agent_id, m.handle, s.image, s.runner_commit, s.runner_commit_date, s.runner_workspace_view
                FROM sandboxes s JOIN members m ON m.id=s.agent_id WHERE s.state='running' AND s.runner_connected_at IS NOT NULL AND m.removed=0 ORDER BY s.id DESC")
                .Where(r => !RunnerVersions.TakesMemory(r.Commit, r.Date, (int?)r.View)).DistinctBy(r => r.AgentId)
                .Select(r => (object)new { agentId = r.AgentId, handle = r.Handle, where = r.Image, sandbox = true, shortCommit = Short(r.Commit) }));
        return list;
    }

    static string? Short(string? commit) => commit is { Length: > 7 } s ? s[..7] : commit;

    static bool IsAgent(SqliteConnection c, long id) => c.ExecuteScalar<string?>("SELECT kind FROM members WHERE id=@id", new { id }) == "agent";

    static string Excerpt(string body) => body.Length > 160 ? body[..160] + "…" : body;
}
