using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A project's library as Project libraries keeps it (<c>libraries</c>). No row: off, and nobody has held the role.</summary>
public sealed class LibraryRow
{
    public long ProjectId { get; set; }
    public bool IsOn { get; set; }
    public long? HolderId { get; set; }
    public long? LeftId { get; set; }
    public string? LeftWhy { get; set; }
    public long? ChangedBy { get; set; }
    public long? ChangedAt { get; set; }
}

/// <summary>What a lead asks of a project's library: turn it on or off (null: leave it), and give the librarian role to a team agent (null: leave it).</summary>
public sealed record LibraryChange(bool? On, long? HolderId);

/// <summary>
/// Library's commands for the librarian role (docs/build/library.md, slice 2; ideas/library-catalogue, "The librarian is a role"): Turn library
/// on, Turn library off and Give librarian role, decided against Library's own views, producing events in <c>library-{project}</c> or refusing.
/// The caller is a lead of the project (the API checks it). One holder per project, a team agent enabled in the project. Turning the library on
/// with nobody holding the role gives it to the built-in librarian, which is enabled in the project if it isn't yet: it is a team agent CoWork
/// knows how to make, and its job is the project's library.
/// </summary>
public static class Libraries
{
    public const string BuiltInLibrarian = "librarian";

    public static string Stream(long projectId) => $"library-{projectId}";

    public static LibraryRow? Of(SqliteConnection c, long projectId) =>
        c.QueryFirstOrDefault<LibraryRow>("SELECT * FROM libraries WHERE project_id=@projectId", new { projectId });

    /// <summary>The built-in librarian, when an admin has set it up (and it isn't removed).</summary>
    public static long? BuiltIn(SqliteConnection c) => c.ExecuteScalar<long?>("SELECT agent_id FROM library_team_agents WHERE built_in=@b ORDER BY agent_id LIMIT 1", new { b = BuiltInLibrarian });

    /// <summary>The team agents enabled in the project: who the role can go to.</summary>
    public static List<long> Candidates(SqliteConnection c, long projectId) =>
        c.Query<long>("SELECT e.agent_id FROM library_enabled e JOIN library_team_agents t ON t.agent_id=e.agent_id WHERE e.project_id=@projectId ORDER BY e.agent_id", new { projectId }).ToList();

    /// <summary>
    /// Decides a lead's change to a project's library. <paramref name="name"/> words an agent for a refusal (its handle) and <paramref name="project"/>
    /// is the project's name. Returns the events, none when nothing changes, or why it is refused.
    /// </summary>
    public static (IReadOnlyList<NewEvent> Events, string? Refused) Decide(IDecisionContext d, long projectId, string project, long by, LibraryChange change, Func<long, string> name)
    {
        var library = d.Query<LibraryRow>("SELECT * FROM libraries WHERE project_id=@projectId", new { projectId }).FirstOrDefault();
        var events = new List<NewEvent>();
        var stream = Stream(projectId);
        long? give = null;

        if (change.HolderId is { } holder)
        {
            if (TeamAgent(d, holder) is not { } builtIn) return Refuse($"@{name(holder)} is a personal agent: the librarian role goes to a team agent.");
            if (!Enabled(d, projectId, holder) && builtIn != BuiltInLibrarian) return Refuse($"@{name(holder)} isn't enabled in {project}. Add it to the project first.");
            if (library?.HolderId != holder) give = holder;
        }

        if (change.On == true && library?.IsOn != true)
        {
            events.Add(new NewEvent(stream, "LibraryTurnedOn", new { projectId }, by));
            if (change.HolderId is null && library?.HolderId is null)
            {
                give = d.Scalar<long?>("SELECT agent_id FROM library_team_agents WHERE built_in=@b ORDER BY agent_id LIMIT 1", new { b = BuiltInLibrarian });
                if (give is null) return Refuse($"An admin sets up the librarian first. Or give the role to another team agent enabled in {project}.");
            }
        }
        else if (change.On == false && library?.IsOn == true)
            events.Add(new NewEvent(stream, "LibraryTurnedOff", new { projectId }, by));

        if (give is { } agentId)
        {
            int? turnedOn = events.Count > 0 ? 0 : null;
            // the built-in librarian comes into the project with its role: it takes work from anyone in it, as a team agent does (Projects'
            // command Add an agent, as its event)
            if (!Enabled(d, projectId, agentId))
                events.Add(new NewEvent($"project-{projectId}", "AgentAddedToProject", new { projectId, agentId, takesWorkFrom = "members" }, by, CausedByIndex: turnedOn));
            events.Add(new NewEvent(stream, "LibrarianRoleGiven", new { projectId, agentId }, by, CausedByIndex: turnedOn));
        }
        return (events, null);
    }

    static (IReadOnlyList<NewEvent>, string?) Refuse(string why) => (Array.Empty<NewEvent>(), why);

    /// <summary>The team agent's built-in name ("" when it is an ordinary team agent), or null when it isn't a team agent here.</summary>
    static string? TeamAgent(IDecisionContext d, long agentId) =>
        d.Query<(long Id, string? BuiltIn)>("SELECT agent_id, built_in FROM library_team_agents WHERE agent_id=@agentId", new { agentId }).Select(x => x.BuiltIn ?? "").FirstOrDefault();

    static bool Enabled(IDecisionContext d, long projectId, long agentId) =>
        d.Scalar<int>("SELECT COUNT(*) FROM library_enabled WHERE project_id=@projectId AND agent_id=@agentId", new { projectId, agentId }) > 0;
}
