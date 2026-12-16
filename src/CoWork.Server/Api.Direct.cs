using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

public static partial class Api
{
    /// <summary>The most people a group message has besides whoever starts it.</summary>
    const int MostInAGroup = 8;

    /// <summary>
    /// Direct and group messages (Conversation; everyday conversation, slice 6): a conversation between members that isn't a channel to them,
    /// stored as a private channel of kind "direct" with no project and its members fixed. Starting one with the same people again opens the
    /// one there is. Nobody else sees it, admins included.
    /// </summary>
    static void MapDirect(RouteGroupBuilder authed)
    {
        authed.MapPost("/direct", async (DirectBody b, HttpContext ctx, Db db, Realtime rt, IEventStore store) =>
        {
            var me = Me(ctx);
            var others = (b.MemberIds ?? []).Where(id => id != me).Distinct().ToArray();
            if (others.Length == 0) return Err(400, "Pick someone to message.");
            if (others.Length > MostInAGroup) return Err(400, $"A group message has at most {MostInAGroup + 1} people.");
            using (var c = db.Open())
            {
                if (b.ProjectId is { } pid && (!Access.CanSeeProject(c, pid, me) || Access.ProjectRole(c, pid, me) is null)) return Err(400, "You can only start it in a project you're in.");
                foreach (var other in others)
                {
                    if (Q.Member(c, other) is not { Removed: false } m) return Err(400, "That person or agent isn't here any more.");
                    if (m.Kind == "agent" && DirectAgentProblem(c, m, me, others, b.ProjectId) is { } problem) return Err(400, problem);
                }
            }
            var (id, created) = await OpenDirect(store, rt, me, others, b.ProjectId);
            return Results.Ok(new { id, created });
        });

        // the agents a person may message, and why not for the others: what New message shows
        authed.MapGet("/direct/agents", (HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            var mine = c.Query<long>("SELECT project_id FROM project_members WHERE member_id=@me", new { me }).ToHashSet();
            return Results.Ok(c.Query<MemberRow>(Q.MemberSelect + " WHERE m.kind='agent' AND m.removed=0 ORDER BY m.handle").Select(a =>
            {
                // the projects it may work in here: one the person is in and the agent is enabled in
                var projects = c.Query<(long Id, string Name)>("SELECT p.id, p.name FROM project_agents pa JOIN projects p ON p.id=pa.project_id WHERE pa.agent_id=@a ORDER BY p.name", new { a = a.Id })
                    .Where(p => mine.Contains(p.Id)).Select(p => new { id = p.Id, name = p.Name }).ToList();
                var owner = a.OwnerId is { } o ? Q.Member(c, o)?.DisplayName : null;
                string? why = a.IsTeamAgent
                    ? projects.Count == 0 ? "a team agent, and in none of your projects" : null
                    : a.OwnerId == me ? null : $"{owner}'s agent: it takes work only from {owner} here. Start a conversation with {owner} and add it there.";
                return new { agentId = a.Id, team = a.IsTeamAgent, ownerId = a.OwnerId, mayMessage = why is null, why, projects, needsProject = a.IsTeamAgent };
            }));
        });

        // its owner lets someone in the conversation give their personal agent work there (the fix a "direct" request runs)
        authed.MapPut("/direct/{id:long}/agents/{agentId:long}/people/{personId:long}", async (long id, long agentId, long personId, HttpContext ctx, Db db, IEventStore store, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                if (Q.Channel(c, id) is not { Kind: "direct" } || !Access.IsChannelMember(c, id, me)) return Err(404, "No such conversation.");
                if (Q.Member(c, agentId) is not { Kind: "agent" } agent || agent.OwnerId != me) return Err(403, "Only the agent's owner can let others give it work.");
                if (!Access.IsChannelMember(c, id, agentId) || !Access.IsChannelMember(c, id, personId)) return Err(400, "They're not both in this conversation.");
            }
            store.Append(d => d.Scalar<int>("SELECT COUNT(*) FROM direct_allowed WHERE channel_id=@id AND agent_id=@agentId AND person_id=@personId", new { id, agentId, personId }) > 0
                ? [] : [new NewEvent($"channel-{id}", "DirectAgentAllowed", new { channelId = id, agentId, personId }, me)]);
            await runner.CatchUpAsync();
            return Results.Ok(new { ok = true });
        });
    }

    /// <summary>The direct or group message <paramref name="me"/> has with <paramref name="others"/> (and in that project, if any): the one there is
    /// (same people, nobody else), or a new one, ChannelCreated and MemberAdded for each. Who may be in it is the caller's to check first.</summary>
    static async Task<(long Id, bool Created)> OpenDirect(IEventStore store, Realtime rt, long me, long[] others, long? projectId)
    {
        var everyone = others.Append(me).Distinct().OrderBy(x => x).ToArray();
        long id = 0; var created = false;
        store.Append(d =>
        {
            created = false;
            // the conversation these people already have, if any: same people, nobody else
            id = d.Query<long>("SELECT id FROM channels WHERE kind='direct' AND project_id IS @project", new { project = projectId }).FirstOrDefault(ch =>
                d.Query<long>("SELECT member_id FROM channel_members WHERE channel_id=@ch ORDER BY member_id", new { ch }).SequenceEqual(everyone));
            if (id != 0) return Array.Empty<NewEvent>();
            id = d.NextId("channels"); created = true;
            var evs = new List<NewEvent>
            {
                new($"channel-{id}", "ChannelCreated", new { channelId = id, name = "dm-" + Guid.NewGuid().ToString("N")[..10], topic = "", isPrivate = true, kind = "direct", creatorId = me, projectId }, me),
            };
            foreach (var m in everyone) evs.Add(new NewEvent($"channel-{id}", "MemberAdded", new { channelId = id, memberId = m }, me, CausedByIndex: 0));
            return evs;
        });
        if (created) { foreach (var m in everyone) await rt.Refresh(m); await rt.ToAll("bootstrap-changed"); }
        return (id, created);
    }

    /// <summary>Why this agent can't be in a direct or group message this person starts, or null: their own personal agent may; another person's
    /// only with its owner in the conversation; a team agent only in a project they're in that it's enabled in. With a project, every agent must
    /// be enabled in it (the project's repositories and budget are what it works with).</summary>
    static string? DirectAgentProblem(Microsoft.Data.Sqlite.SqliteConnection c, MemberRow agent, long me, long[] others, long? projectId)
    {
        var inProject = projectId is { } p && c.ExecuteScalar<int>("SELECT COUNT(*) FROM project_agents WHERE project_id=@p AND agent_id=@a", new { p, a = agent.Id }) > 0;
        if (agent.IsTeamAgent)
            return projectId is null ? $"{agent.Handle} is a team agent: pick the project it works in."
                : inProject ? null : $"{agent.Handle} isn't in that project.";
        if (agent.OwnerId != me && !(agent.OwnerId is { } o && others.Contains(o)))
            return $"{agent.Handle} is {Q.Member(c, agent.OwnerId ?? 0)?.DisplayName ?? "someone"}'s agent: start a conversation with them and add it there.";
        return projectId is null || inProject ? null : $"{agent.Handle} isn't in that project.";
    }
}
