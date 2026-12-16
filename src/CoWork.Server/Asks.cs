namespace CoWork.Server;

/// <summary>
/// Conversation's side of the Ask contract (<see cref="CoWork.Contracts.Ask"/>): another context asks whoever answers for an agent in its thread.
/// The ask is the same card an agent's own permission asks make: PermissionRequested on the thread's stream, answered with PermissionGranted or
/// PermissionDenied (<see cref="Dispatcher.Answer"/>). Who answers is still decided here (<see cref="Dispatcher.Answerers"/>), a rule that
/// belongs to Agents: a tension the board for access on demand marks.
/// </summary>
public static class Asks
{
    /// <summary>The ask, as the event that opens it. Run inside the asker's decision, so its request and its ask are one commit.</summary>
    public static NewEvent Ask(IDecisionContext ctx, CoWork.Contracts.Ask a, long? behalf, string? turn)
    {
        var owner = ctx.Scalar<long>("SELECT owner_id FROM agents WHERE member_id=@a", new { a = a.AgentId });
        var (answerer, leads) = Dispatcher.Answerers(ctx, a.AgentId, a.ThreadId, owner);
        var channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@t", new { t = a.ThreadId });
        // every lead of the thread's project: a lead may choose an option only leads may (Allow for the project), whoever answers first
        var projectLeads = ctx.Query<long>(@"SELECT pm.member_id FROM project_members pm JOIN channels ch ON ch.project_id=pm.project_id
            WHERE ch.id=@channelId AND pm.role='lead' ORDER BY pm.member_id", new { channelId }).ToArray();
        return new NewEvent($"thread-{a.ThreadId}", "PermissionRequested", new
        {
            postId = ctx.NextId("posts"), channelId, requestId = a.RequestId, agentId = a.AgentId, ownerId = answerer, agentOwnerId = owner,
            leadIds = leads, leadAfter = leads.Length == 0 ? (long?)null : Db.Now() + (answerer == 0 ? 0 : Dispatcher.LeadAfterMs),
            title = a.Title, options = a.Options, why = a.Why, about = a.About, leadsOnly = a.LeadsOnly, projectLeadIds = projectLeads, details = a.Details,
        }, a.AgentId, behalf, turn);
    }
}
