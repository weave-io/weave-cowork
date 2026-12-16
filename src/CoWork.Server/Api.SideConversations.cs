using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

/// <summary>Talk privately (Conversation, side conversations): which agent, the post it's about in the thread (none: the whole thread), and what
/// the person writes (<paramref name="Body"/>). <paramref name="ProjectId"/> picks where a team agent works; by default the thread's project when it's enabled there.</summary>
public record TalkPrivatelyBody(long AgentId, long? PostId, string? Body, string? ClientId = null, long? ProjectId = null);

public static partial class Api
{
    /// <summary>
    /// Side conversations (Conversation; side conversations, slice 1): a person talks privately with an agent about a thread, without anyone in
    /// the thread seeing it. The command TalkPrivately checks that the person can see the thread and may message the agent directly (the rules
    /// of <see cref="DirectAgentProblem"/>), then does what a direct message does: their direct message with the agent (made if there's none)
    /// gets the message, as MessagePosted with <c>about: { threadId, postId }</c>, and it opens a thread of its own there. The agent is told
    /// which thread and post it is about (<see cref="Dispatcher.Wrap"/>) and reads it itself.
    /// </summary>
    static void MapSideConversations(RouteGroupBuilder authed)
    {
        authed.MapPost("/threads/{rootId:long}/side-conversations", async (long rootId, TalkPrivatelyBody b, HttpContext ctx, Db db, IEventStore store, Realtime rt, Dispatcher d) =>
        {
            var me = Me(ctx);
            var text = (b.Body ?? "").Trim();
            long? projectId;
            Dispatcher.About about;
            using (var c = db.Open())
            {
                // the thread: a post that isn't a reply, in a channel this person sees now
                if (Q.Post(c, rootId) is not { ThreadId: null } root || !Access.CanSee(c, root.ChannelId, me)) return Err(404, "No such thread.");
                if (b.PostId is { } pid && pid != rootId && Q.Post(c, pid)?.ThreadId != rootId) return Err(400, "That message isn't in this thread.");
                if (text.Length == 0) return Err(400, "Write something first.");
                if (text.Length > 8000) return Err(400, "That's too long (8,000 characters at most).");
                if (b.ClientId is { Length: > 64 }) return Err(400, "That message's id is too long.");
                if (Q.Member(c, b.AgentId) is not { Kind: "agent", Removed: false } agent) return Err(400, "That agent isn't here any more.");
                projectId = b.ProjectId ?? ProjectToTalkIn(c, agent, me, Q.Channel(c, root.ChannelId)!.ProjectId);
                if (projectId is { } p && (!Access.CanSeeProject(c, p, me) || Access.ProjectRole(c, p, me) is null)) return Err(400, "You can only talk to it in a project you're in.");
                if (DirectAgentProblem(c, agent, me, [], projectId) is { } problem) return Err(400, problem);
                about = new Dispatcher.About(rootId, b.PostId, Q.Channel(c, root.ChannelId)!.Name);
            }
            var (channelId, created) = await OpenDirect(store, rt, me, [b.AgentId], projectId);
            var clientId = string.IsNullOrWhiteSpace(b.ClientId) ? null : b.ClientId;
            var postId = await d.Post(me, channelId, null, text, clientId: clientId, about: about);
            if (postId is null) return Err(409, "That message was already sent somewhere else.");
            // in a direct message with one agent, each message opens a thread of its own: this one's root is the message
            return Results.Ok(new { channelId, threadId = postId, postId, created });
        });

        // Side conversations by person and thread (slice 3): the tabs beside a thread, the caller's own only. A thread they no longer see has none.
        authed.MapGet("/threads/{rootId:long}/side-conversations", (long rootId, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (Q.Post(c, rootId) is not { ThreadId: null } root || !Access.CanSee(c, root.ChannelId, me)) return Err(404, "No such thread.");
            return Results.Ok(SideConversations.About(c, me, rootId));
        });

        // ... and under Direct messages: what the latest side conversation in each of the caller's direct messages is about.
        authed.MapGet("/side-conversations", (HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            return Results.Ok(SideConversations.LatestPerDirectMessage(c, Me(ctx)));
        });

        // Draft replies (slice 5): this person's drafts for a thread (for their reply box in it), or drafted in it (their side conversation's
        // cards). Only theirs: nobody else's drafts, and nothing for a thread they can't see.
        authed.MapGet("/threads/{rootId:long}/drafts", (long rootId, HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            if (Q.Post(c, rootId) is not { ThreadId: null } root || !Access.CanSee(c, root.ChannelId, me)) return Err(404, "No such thread.");
            return Results.Ok(DraftReplies.Of(c, me, rootId));
        });
    }

    /// <summary>Where a side conversation with this agent works when the person doesn't say: a personal agent in its own direct message (no project);
    /// a team agent in the thread's project when it's enabled there and the person is in it, else the first project of theirs it's enabled in.</summary>
    static long? ProjectToTalkIn(Microsoft.Data.Sqlite.SqliteConnection c, MemberRow agent, long me, long? threadsProject)
    {
        if (!agent.IsTeamAgent) return null;
        var shared = c.Query<long>(@"SELECT p.id FROM project_agents pa JOIN projects p ON p.id=pa.project_id
            JOIN project_members pm ON pm.project_id=p.id AND pm.member_id=@me WHERE pa.agent_id=@a ORDER BY p.name", new { a = agent.Id, me }).ToList();
        return threadsProject is { } t && shared.Contains(t) ? t : shared.Count > 0 ? shared[0] : null;
    }
}
