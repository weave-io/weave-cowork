using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// An agent's projects, for its page in Settings (docs/build/settings.md, slice 2): each project it's enabled in, who leads it, who it takes
/// work from there, and its boundary there in sentences (<see cref="Boundary"/>). An admin and the agent's owner see every project it's in
/// (the owner answers for it wherever it is); anyone else sees the ones they're in, as a project is seen only by its people and admins.
/// </summary>
public static class AgentProjects
{
    public static List<object> For(SqliteConnection c, MemberRow agent, long me, bool online, int idleSeconds)
    {
        var everywhere = agent.OwnerId == me || Access.IsAdmin(c, me);
        var enabled = c.Query<(long ProjectId, string TakesWorkFrom)>(@"SELECT pa.project_id, pa.takes_work_from FROM project_agents pa JOIN projects p ON p.id=pa.project_id
            WHERE pa.agent_id=@a ORDER BY p.name COLLATE NOCASE, p.id", new { a = agent.Id });
        var projects = new List<object>();
        foreach (var (projectId, from) in enabled)
        {
            if (!everywhere && !Access.CanSeeProject(c, projectId, me)) continue;
            var project = Projects.Get(c, projectId)!;
            var leads = c.Query<string>(@"SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id
                WHERE pm.project_id=@p AND pm.role='lead' AND m.removed=0 ORDER BY m.display_name", new { p = projectId }).ToList();
            projects.Add(new { id = project.Id, name = project.Name, leads, takesWorkFrom = from, boundary = Boundary.For(c, project, agent, from, online, idleSeconds) });
        }
        return projects;
    }
}
