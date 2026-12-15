using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

public class MemberRow
{
    public long Id { get; set; }
    public string? StatusEmoji { get; set; }
    public string? StatusText { get; set; }
    public long? StatusUntil { get; set; }
    public string Kind { get; set; } = "";
    public string Handle { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public long CreatedAt { get; set; }
    public bool Removed { get; set; }
    public string? Role { get; set; }          // people only
    public long? OwnerId { get; set; }         // agents only
    public string? About { get; set; }
    public string? Instructions { get; set; }
    public string? HarnessCommand { get; set; }
    public string? AgentFolder { get; set; }   // agents.workspace (the stored name)
    public string? RunnerHost { get; set; }
    public bool HasToken { get; set; }
    public string Placement { get; set; } = "runner";   // agents: runner (a personal agent: its owner connects a runner) | pool (a team agent: a sandbox per thread)
    public string? Image { get; set; }
    public string? Model { get; set; }
    public string? HarnessProfile { get; set; }      // team agents: opencode-2.4.1, claude-code, own-image
    public bool IsTeamAgent => Placement == "pool";
}

public class ChannelRow
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Topic { get; set; } = "";
    public bool IsPrivate { get; set; }
    public string Kind { get; set; } = "text";
    public long CreatorId { get; set; }
    public long CreatedAt { get; set; }
    public long? ProjectId { get; set; }
    public string? ForumTags { get; set; }      // a forum: its tags (JSON array)
    public long? AnsweredBy { get; set; }       // a forum: the agent that answers every new post first
    public IReadOnlyList<string> Tags => string.IsNullOrEmpty(ForumTags) ? [] : System.Text.Json.JsonSerializer.Deserialize<string[]>(ForumTags) ?? [];
}

public class PostRow
{
    public long Id { get; set; }
    public long ChannelId { get; set; }
    public long? ThreadId { get; set; }
    public long AuthorId { get; set; }
    public string Body { get; set; } = "";
    public string Kind { get; set; } = "text";
    public string? Meta { get; set; }
    public long? EditedAt { get; set; }
    public long? PinnedBy { get; set; }
    public bool Streaming { get; set; }
    public long CreatedAt { get; set; }
    public long Position { get; set; }
    public int ReplyCount { get; set; }
    public bool HasThread { get; set; }
    /// <summary>The id the author's browser gave the message before sending it (null for agents' posts and older ones).</summary>
    public string? ClientId { get; set; }
    /// <summary>The reply that ends a team agent's turn: what the turn used through the gateway, the model it asked for, and the agent's harness.</summary>
    public long? TurnTokens { get; set; }
    public string? TurnModel { get; set; }
    public string? AuthorProfile { get; set; }
}

public static class Q
{
    /// <summary>Members: people and agents, nothing else. A service has a row in `members` only so its posts have an author (039_services.sql);
    /// it is left out here, so no member list, mention, channel or project membership or grant ever sees it.</summary>
    public const string MemberSelect = @"
        SELECT m.id, m.kind, m.handle, m.display_name, m.created_at, m.removed,
               p.role AS role, p.status_emoji, p.status_text, p.status_until, a.owner_id, a.about, a.instructions, a.harness_command, a.workspace AS agent_folder, a.runner_host,
               (rs.token_hash IS NOT NULL) AS has_token, COALESCE(a.placement,'runner') AS placement, a.image, a.model, a.harness_profile
        FROM (SELECT * FROM members WHERE kind IN ('person','agent')) m LEFT JOIN people p ON p.member_id = m.id LEFT JOIN agents a ON a.member_id = m.id LEFT JOIN runner_secrets rs ON rs.agent_id = m.id";

    public static MemberRow? Member(SqliteConnection c, long id) =>
        c.QueryFirstOrDefault<MemberRow>(MemberSelect + " WHERE m.id=@id", new { id });

    public static ChannelRow? Channel(SqliteConnection c, long id) =>
        c.QueryFirstOrDefault<ChannelRow>("SELECT * FROM channels WHERE id=@id", new { id });

    public const string PostSelect = @"
        SELECT p.*, (SELECT COUNT(*) FROM posts r WHERE r.thread_id = p.id AND r.kind = 'text' AND r.deleted = 0) AS reply_count,
               (SELECT pinned_by FROM pins WHERE post_id = p.id) AS pinned_by,
               (SELECT COUNT(*) FROM threads t WHERE t.root_id = p.id) AS has_thread,
               mu.prompt_tokens + mu.completion_tokens AS turn_tokens, mu.model AS turn_model, a.harness_profile AS author_profile
        FROM (SELECT * FROM posts WHERE deleted = 0) p
        LEFT JOIN model_usage mu ON p.turn IS NOT NULL AND mu.thread_id = p.thread_id AND mu.agent_id = p.author_id AND mu.turn = p.turn
          AND p.id = (SELECT MAX(q.id) FROM posts q WHERE q.thread_id = p.thread_id AND q.turn = p.turn AND q.kind = 'text' AND q.deleted = 0)
        LEFT JOIN agents a ON mu.thread_id IS NOT NULL AND a.member_id = p.author_id";

    public static PostRow? Post(SqliteConnection c, long id) =>
        c.QueryFirstOrDefault<PostRow>(PostSelect + " WHERE p.id=@id", new { id });

    /// <summary>The stream a post's events are in: a top-level post in its channel's, a reply in its thread's.</summary>
    public static string StreamOf(PostRow p) => p.ThreadId is { } t ? $"thread-{t}" : $"channel-{p.ChannelId}";

    public static object PostDto(PostRow p, IReadOnlyList<string>? threadAgents = null, ThreadStatus.Status? threadStatus = null, string? threadTitle = null,
        IReadOnlyList<Reactions.OnPost>? reactions = null, object? threadAutomation = null) => new
    {
        id = p.Id, channelId = p.ChannelId, threadId = p.ThreadId, authorId = p.AuthorId, body = p.Body, kind = p.Kind,
        meta = string.IsNullOrEmpty(p.Meta) ? null : JsonNode.Parse(p.Meta), streaming = p.Streaming, createdAt = p.CreatedAt, position = p.Position,
        replyCount = p.ReplyCount, hasThread = p.HasThread || p.ReplyCount > 0,
        clientId = p.ClientId,  // the author's browser matches it to the message it showed as sending
        threadAgents,
        threadStatus,           // a thread's root: where its work stands (starting, working, waiting, done)
        threadTitle,            // a thread's root: the thread's title (brief 8)
        threadAutomation,       // a thread's root: the automation whose run started the thread, its run and who answers for it
        // the reply that ends a team agent's turn: which harness answered, with which model, and what the turn used ("Claude Code · claude-sonnet-5-5 · 41k tokens")
        turnUsage = p.TurnTokens is > 0 ? new { harness = HarnessProfiles.Find(p.AuthorProfile)?.Harness, model = p.TurnModel, tokens = p.TurnTokens } : null,
        reactions = reactions ?? Array.Empty<Reactions.OnPost>(),
        editedAt = p.EditedAt,
        pinnedBy = p.PinnedBy,      // who pinned it to its channel, if anyone      // when its author last edited it (its versions: GET /api/posts/{id}/history)   // each emoji once, in the order it was first added, with who added it
    };

    public static List<string> ThreadAgentHandles(SqliteConnection c, long threadId) =>
        c.Query<string>(@"SELECT m.handle FROM thread_agents ta JOIN members m ON m.id = ta.agent_id WHERE ta.thread_id=@threadId ORDER BY m.handle",
            new { threadId }).ToList();

    public static object FullPostDto(SqliteConnection c, long id)
    {
        var p = Post(c, id)!;
        return PostDto(p, p.ThreadId is null ? ThreadAgentHandles(c, p.Id) : null, p.ThreadId is null && p.HasThread ? ThreadStatus.Of(c, p.Id) : null,
            p.ThreadId is null && p.HasThread ? ThreadList.TitleFor(c, p.Id) : null, Reactions.Of(c, [p.Id]).GetValueOrDefault(p.Id),
            p.ThreadId is null && p.HasThread ? AutomationRuns.ThreadStartedBy(c, p.Id) : null);
    }

    public static object MemberDto(MemberRow m, bool online) => new
    {
        id = m.Id, kind = m.Kind, handle = m.Handle, displayName = m.DisplayName, removed = m.Removed,
        role = m.Role, ownerId = m.OwnerId, about = m.About, online,
        // a person's status (slice 12), while it lasts; an agent's is what CoWork knows about it, worked out on screen
        personStatus = m.StatusText is { Length: > 0 } && (m.StatusUntil is null || m.StatusUntil > Db.Now()) ? new { emoji = m.StatusEmoji, text = m.StatusText, until = m.StatusUntil } : null,
        harnessCommand = m.HarnessCommand is null ? null : JsonSerializer.Deserialize<string[]>(m.HarnessCommand),
        // a team agent has no machine: one in runner_host came from a runner enrolled for it before that was refused
        agentFolder = m.AgentFolder, runnerHost = m.IsTeamAgent ? null : m.RunnerHost, connected = m.HasToken || m.IsTeamAgent,
        placement = m.Kind == "agent" ? m.Placement : null, image = m.Image, model = m.Model,
    };
}
