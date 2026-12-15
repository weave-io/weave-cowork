namespace CoWork.Server;

/// <summary>
/// Agents' view "Who it takes work from" (tasks-from-mentions): which projects each agent is in and its grant there, the people in each project,
/// and which personal agents have an enrolled runner. Built inline from Projects' events (AgentAddedToProject, AgentGrantsChanged,
/// AgentRemovedFromProject, ProjectMemberAdded and Removed) and the agent's own (RunnerEnrolled, TokenRevoked, AgentRemoved), so Agents decides
/// whether an agent takes work from its own view, never from Projects' tables.
/// </summary>
public sealed class WhoAgentsTakeWorkFrom : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "AgentAddedToProject":
            case "AgentGrantsChanged":
                x.Execute(@"INSERT INTO work_grants(project_id, agent_id, takes_work_from) VALUES (@p,@a,@from)
                            ON CONFLICT(project_id, agent_id) DO UPDATE SET takes_work_from=@from",
                    new { p = e.Long("projectId"), a = e.Long("agentId"), from = e.Str("takesWorkFrom") ?? "members" });
                break;
            case "AgentRemovedFromProject":
                x.Execute("DELETE FROM work_grants WHERE project_id=@p AND agent_id=@a", new { p = e.Long("projectId"), a = e.Long("agentId") });
                break;
            case "ProjectMemberAdded":
                x.Execute("INSERT OR IGNORE INTO work_grant_people(project_id, person_id) VALUES (@p,@m)", new { p = e.Long("projectId"), m = e.Long("memberId") });
                break;
            case "ProjectMemberRemoved":
                x.Execute("DELETE FROM work_grant_people WHERE project_id=@p AND person_id=@m", new { p = e.Long("projectId"), m = e.Long("memberId") });
                break;
            case "PersonRemoved":
                x.Execute("DELETE FROM work_grant_people WHERE person_id=@m", new { m = e.Long("memberId") });
                break;
            case "RunnerEnrolled":
                x.Execute("INSERT OR IGNORE INTO work_runners(agent_id) VALUES (@a)", new { a = e.Long("agentId") });
                break;
            case "TokenRevoked":
                x.Execute("DELETE FROM work_runners WHERE agent_id=@a", new { a = e.Long("agentId") });
                break;
            case "AgentRemoved":
                x.Execute("DELETE FROM work_runners WHERE agent_id=@a", new { a = e.Long("agentId") });
                x.Execute("DELETE FROM work_grants WHERE agent_id=@a", new { a = e.Long("agentId") });
                break;
        }
    }

    /// <summary>The agent's grant in the project ("owner" or "members"), or null when it isn't in the project.</summary>
    public static string? Grant(IDecisionContext ctx, long projectId, long agentId) =>
        ctx.Scalar<string>("SELECT takes_work_from FROM work_grants WHERE project_id=@projectId AND agent_id=@agentId", new { projectId, agentId });

    /// <summary>Whether the person is in the project, so a "members" grant takes work from them.</summary>
    public static bool InProject(IDecisionContext ctx, long projectId, long personId) =>
        ctx.Scalar<int>("SELECT COUNT(*) FROM work_grant_people WHERE project_id=@projectId AND person_id=@personId", new { projectId, personId }) > 0;

    /// <summary>An agent that can be given work: a team agent (a pool starts it), or a personal agent whose runner enrolled. As SQL on `m` (members)
    /// and `a` (agents).</summary>
    public const string HasRunner = "(a.placement='pool' OR m.id IN (SELECT agent_id FROM work_runners))";
}
