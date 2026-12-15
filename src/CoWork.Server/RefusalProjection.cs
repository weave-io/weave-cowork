namespace CoWork.Server;

/// <summary>
/// Mentions that didn't reach their agent, read for the two people they matter to (decided 12 December 2026): whoever asked sees a private line
/// under their post, and whoever can fix it gets a request. Built from `WorkRefused` (the agent's grant refused: owner, members) and
/// `MentionUnreachable` (it isn't in the project or the channel, or has no runner), each for the person it was on behalf of. A refusal is fixed
/// once what its request asks for happens, by whoever and however: the grant widened, the person added to the project, the agent added to the
/// project or the channel, a runner enrolled. Who may fix one isn't kept here: it's read from who may do it now (<see cref="Refusals"/>).
/// </summary>
public sealed class RefusalProjection : IAsyncProjection
{
    public string Name => "refusals";
    public string Title => "Private lines and requests";
    public string[] Tables => new[] { "refusal_dismissals", "refusal_settings", "refusals" };

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "WorkRefused":
            case "MentionUnreachable":
                if (e.OnBehalfOf is not { } asker) break;
                x.Execute(@"INSERT OR IGNORE INTO refusals(position, reason, agent_id, asker_id, post_id, channel_id, project_id, occurred_at)
                    VALUES (@pos,@reason,@agent,@asker,@post,@channel,@project,@at)",
                    new
                    {
                        // a WorkRefused from before Give work says only its grant
                        pos = e.Position, reason = e.Str("reason") ?? e.Str("grant"), agent = e.Long("agentId"), asker,
                        post = e.Long("askedIn"), channel = e.Long("channelId"), project = e.LongOrNull("projectId"), at = e.OccurredAt,
                    });
                break;
            case "AgentGrantsChanged" when e.Str("takesWorkFrom") == "members":
                Fixed(x, e, "reason='owner' AND project_id=@project AND agent_id=@agent", new { project = e.Long("projectId"), agent = e.Long("agentId") });
                break;
            case "ProjectMemberAdded":
                Fixed(x, e, "reason='members' AND project_id=@project AND asker_id=@person", new { project = e.Long("projectId"), person = e.Long("memberId") });
                break;
            case "AgentAddedToProject":
                Fixed(x, e, "reason='project' AND project_id=@project AND agent_id=@agent", new { project = e.Long("projectId"), agent = e.Long("agentId") });
                break;
            case "MemberAdded":
                Fixed(x, e, "reason='channel' AND channel_id=@channel AND agent_id=@agent", new { channel = e.Long("channelId"), agent = e.Long("memberId") });
                break;
            case "DirectAgentAllowed":
                Fixed(x, e, "reason='direct' AND channel_id=@channel AND agent_id=@agent AND asker_id=@person", new { channel = e.Long("channelId"), agent = e.Long("agentId"), person = e.Long("personId") });
                break;
            case "RunnerEnrolled":
                Fixed(x, e, "reason='runner' AND agent_id=@agent", new { agent = e.Long("agentId") });
                break;
            case "PrivateLineClosed":
                x.Execute("UPDATE refusals SET closed=1 WHERE position=@line AND asker_id=@person", new { line = e.Long("lineId"), person = e.ActorId });
                break;
            case "RequestDismissed":
                x.Execute("INSERT OR IGNORE INTO refusal_dismissals VALUES (@person,@request)", new { person = e.ActorId, request = e.Long("requestId") });
                break;
            case "RequestsBaselineSet":
                x.Execute("INSERT OR REPLACE INTO refusal_settings VALUES ('baseline',@pos)", new { pos = e.Position });
                break;
        }
    }

    private static void Fixed(ProjectionContext x, StoredEvent e, string which, object args)
    {
        var p = new Dapper.DynamicParameters(args);
        p.Add("by", e.ActorId); p.Add("at", e.OccurredAt); p.Add("pos", e.Position);
        x.Execute($"UPDATE refusals SET fixed_by=@by, fixed_at=@at WHERE fixed_at IS NULL AND position < @pos AND {which}", p);
    }
}
