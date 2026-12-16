namespace CoWork.Server;

/// <summary>
/// Library's views, inline (docs/build/library.md, slice 2). <c>libraries</c>, Project libraries: each project's library, on or off, who holds
/// the librarian role, and who last changed it and when, from the <c>library-{project}</c> stream. A holder taken out of the project or removed
/// leaves the role vacant, and the view says who left and why. <c>library_team_agents</c> and <c>library_enabled</c>: the team agents the role
/// can go to (which is the built-in librarian) and the projects each is enabled in, built from Agents' and Projects' events, so Library decides
/// from its own view, never from their tables. And the filing queue (<see cref="FilingQueue"/>), which reads whether a library is on from
/// <c>libraries</c> as each event comes, so it's replayed with it.
/// </summary>
public sealed class LibraryProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        Libraries(x, e);
        FilingQueue.Apply(x, e);           // the filing queue, and the facts and topics Library's commands decide from (slices 4 and 5)
        FilingRounds.Apply(x, e);          // the library channel and filing rounds
    }

    static void Libraries(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "LibraryTurnedOn":
            case "LibraryTurnedOff":
                x.Execute(@"INSERT INTO libraries(project_id, is_on, changed_by, changed_at) VALUES (@p,@on,@by,@at)
                            ON CONFLICT(project_id) DO UPDATE SET is_on=@on, changed_by=@by, changed_at=@at",
                    new { p = e.Long("projectId"), on = e.Type == "LibraryTurnedOn" ? 1 : 0, by = e.ActorId, at = e.OccurredAt });
                break;
            case "LibrarianRoleGiven":
                x.Execute(@"INSERT INTO libraries(project_id, holder_id, changed_by, changed_at) VALUES (@p,@a,@by,@at)
                            ON CONFLICT(project_id) DO UPDATE SET holder_id=@a, left_id=NULL, left_why=NULL, changed_by=@by, changed_at=@at",
                    new { p = e.Long("projectId"), a = e.Long("agentId"), by = e.ActorId, at = e.OccurredAt });
                break;

            // the team agents the role can go to
            case "AgentCreated" when e.Str("placement") == "pool":
                x.Execute("INSERT OR REPLACE INTO library_team_agents(agent_id, built_in) VALUES (@a,@builtIn)", new { a = e.Long("agentId"), builtIn = e.Str("builtIn") });
                break;
            case "AgentRemoved":
            {
                var a = e.Long("agentId");
                x.Execute("DELETE FROM library_team_agents WHERE agent_id=@a", new { a });
                x.Execute("DELETE FROM library_enabled WHERE agent_id=@a", new { a });
                x.Execute("UPDATE libraries SET holder_id=NULL, left_id=@a, left_why='removed' WHERE holder_id=@a", new { a });
                break;
            }
            case "AgentAddedToProject":
                x.Execute("INSERT OR IGNORE INTO library_enabled(project_id, agent_id) VALUES (@p,@a)", new { p = e.Long("projectId"), a = e.Long("agentId") });
                break;
            case "AgentRemovedFromProject":
            {
                var (p, a) = (e.Long("projectId"), e.Long("agentId"));
                x.Execute("DELETE FROM library_enabled WHERE project_id=@p AND agent_id=@a", new { p, a });
                x.Execute("UPDATE libraries SET holder_id=NULL, left_id=@a, left_why='left the project' WHERE project_id=@p AND holder_id=@a", new { p, a });
                break;
            }
        }
    }
}
