using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// An agent's boundary in a project, in plain sentences (the design's "boundary of an agent"): what it sees, who it takes work from, what it
/// works on, what it reaches, who it asks, what it spends, what it remembers, when it stops. Every sentence is computed from the data the server
/// enforces (the project's channels and members, the grant, the workspaces and the agent's runner), so if a rule changes, so does its sentence.
/// Text between backticks is code (a branch, a path).
/// </summary>
public static class Boundary
{
    public sealed record Line(string Key, string Label, string Text);

    public static object For(SqliteConnection c, ProjectRow project, MemberRow agent, string takesWorkFrom, bool online, int idleSeconds = Sandboxes.DefaultIdleSeconds)
    {
        var owner = agent.OwnerId is { } o ? Q.Member(c, o) : null;
        var ownerName = owner?.DisplayName ?? "its owner";
        var host = agent.RunnerHost;
        var machine = host ?? "its owner's machine";
        var lines = new List<Line>();

        // sees: the project's public channels, the private ones it was added to, the threads it's in; and anything it was added to outside
        var inProject = c.Query<ChannelRow>(@"SELECT * FROM channels WHERE project_id=@p AND kind NOT IN ('direct','library') AND (is_private=0 OR id IN (SELECT channel_id FROM channel_members WHERE member_id=@a))
            ORDER BY kind='voice', name", new { p = project.Id, a = agent.Id }).ToList();
        var elsewhere = c.Query<ChannelRow>(@"SELECT * FROM channels WHERE (project_id IS NULL OR project_id<>@p) AND kind NOT IN ('direct','library') AND id IN (SELECT channel_id FROM channel_audience WHERE member_id=@a)
            ORDER BY name", new { p = project.Id, a = agent.Id }).ToList();
        string Ch(ChannelRow ch) => ch.Kind == "voice" ? "🔊 " + ch.Name : "#" + ch.Name;
        var sees = inProject.Count == 0 ? $"{project.Name} has no channels yet." : $"{project.Name}'s channels ({Projects.List(inProject.Select(Ch).ToList())}) and the threads it's in.";
        sees += elsewhere.Count == 0 ? " Not other projects or channels." : $" Outside this project, only {Projects.List(elsewhere.Select(Ch).ToList())}, where it was added.";
        lines.Add(new("sees", "Sees", sees));

        // takes work from
        var people = c.Query<string>(@"SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@p AND m.removed=0
            ORDER BY pm.role='lead' DESC, m.display_name", new { p = project.Id }).ToList();
        lines.Add(new("takesWorkFrom", "Takes work from", takesWorkFrom == "owner"
            ? $"Only {ownerName}. Anyone else who mentions it gets a short reply: \"{agent.Handle} only takes work from {ownerName}.\""
            : $"Anyone in {project.Name}: {Projects.List(people)}."));

        if (agent.IsTeamAgent) return Template(c, project, agent, takesWorkFrom, lines, ownerName, idleSeconds);

        // works on
        var all = Projects.Folders(c, project.Id);
        var chosen = Projects.FolderFor(all, host);
        var unreachable = all.Where(w => w.Kind == "folder" && !w.ReachableFrom(host)).ToList();
        string works;
        if (chosen is null) works = $"No repository or folder it can use: each thread gets an empty workspace on {machine}.";
        else if (chosen.Kind == "repository")
            works = $"`{chosen.Name}` (`{chosen.Url}`, branch `{chosen.Branch}`), cloned on {machine}, in a worktree per thread on its own `cowork/<thread>` branch. A hook refuses pushes to `{chosen.Branch}`.";
        else works = $"`{chosen.Name}`, the folder `{chosen.Path}` on {chosen.Host}: a worktree per thread on its own `cowork/<thread>` branch if it's a git folder, else the folder itself.";
        foreach (var u in unreachable) works += $" Can't reach `{u.Name}`: that folder is on {u.Host}.";
        lines.Add(new("worksOn", "Works on", works));

        lines.Add(new("reaches", "Reaches", $"Anything {machine} can. Its runner has no sandbox."));
        lines.Add(new("asks", "Asks", $"{ownerName}, its owner, whenever the harness asks permission. Everyone else sees that it's waiting for {ownerName}."));
        lines.Add(new("spends", "Spends", $"{ownerName}'s own model access on {machine}. CoWork doesn't count it."));
        // Memory ("the harnesses' own memory", ideas/memory): a personal agent's harness is its owner's, so CoWork leaves its memory alone and says so plainly
        lines.Add(new("remembers", "Remembers", $"A data folder of its own for {project.Name} on {machine}: what its harness keeps here doesn't mix with its other projects, and its sign-in carries over. "
            + $"Its harness may also keep a memory of its own on {machine}, outside CoWork: nobody in CoWork can see it or make it forget."));
        lines.Add(new("stops", "Stops", $"When its turn ends; agent-to-agent turns stop after 3 without a person. While {machine} is offline, requests wait for it."));

        return new
        {
            project = new { id = project.Id, name = project.Name },
            agent = new { id = agent.Id, handle = agent.Handle, displayName = agent.DisplayName, about = agent.About ?? "", ownerId = agent.OwnerId, ownerName, runnerHost = host, online,
                harnessCommand = System.Text.Json.JsonSerializer.Deserialize<string[]>(agent.HarnessCommand ?? "[]") },
            takesWorkFrom,
            inProject = c.ExecuteScalar<int>("SELECT COUNT(*) FROM project_agents WHERE project_id=@p AND agent_id=@a", new { p = project.Id, a = agent.Id }) > 0,
            sandboxed = false,
            lines,
            warning = $"Runs unsandboxed on {machine}. It can read and change anything the runner's account can there. Threads show this to everyone.",
        };
    }

    /// <summary>A team agent's boundary: a sandbox per thread on a pool, the server's model access through the gateway, whoever started the
    /// thread answers its asks. Round 1 doesn't enforce the network list yet, and the sentence says so.</summary>
    static object Template(SqliteConnection c, ProjectRow project, MemberRow agent, string takesWorkFrom, List<Line> lines, string ownerName, int idleSeconds)
    {
        var pools = c.Query<string>("SELECT name FROM pools WHERE removed=0 AND enrolled_at IS NOT NULL ORDER BY id").ToList();
        var where = pools.Count == 0 ? "a pool (none is connected yet)" : Projects.List(pools);
        var chosen = Projects.FolderFor(Projects.Folders(c, project.Id), null);
        var leads = c.Query<string>("SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@p AND pm.role='lead' AND m.removed=0 ORDER BY m.display_name", new { p = project.Id }).ToList();
        lines.Add(new("worksOn", "Works on", chosen is null
            ? $"An empty workspace in each thread's own sandbox on {where}."
            : $"`{chosen.Name}` (`{chosen.Url}`, branch `{chosen.Branch}`): {where} keeps a mirror, and each thread gets a copy on its own `cowork/<thread>` branch in its sandbox's volume. The sandbox holds no push credential."));
        var hosts = c.Query<string>("SELECT host FROM project_network WHERE project_id=@p ORDER BY host", new { p = project.Id }).Select(h => $"`{h}`").ToList();
        lines.Add(new("reaches", "Reaches", $"Only the server, its model gateway and {project.Name}'s network list ({(hosts.Count == 0 ? "empty so far" : Projects.List(hosts))}). The sandbox has no network of its own; for any other host the pool's proxy asks whoever started the thread."));
        lines.Add(new("asks", "Asks", $"Whoever started the thread; {(leads.Count == 0 ? "an admin" : Projects.List(leads))} if they haven't answered in 30 minutes. Everyone else sees that it's waiting."));
        var caps = Budgets.Of(c, project.Id);
        var capText = new List<string>();
        if (caps.ThreadTokens is { } tt || caps.ThreadUsd is not null) capText.Add("a thread at most " + string.Join(" or ", new[] { caps.ThreadTokens is { } a ? Budgets.Count(a, "tokens") : null, caps.ThreadUsd is { } b ? Budgets.Count(b, "usd") : null }.Where(x => x is not null)));
        if (caps.MonthTokens is not null || caps.MonthUsd is not null) capText.Add("a month " + string.Join(" or ", new[] { caps.MonthTokens is { } a ? Budgets.Count(a, "tokens") : null, caps.MonthUsd is { } b ? Budgets.Count(b, "usd") : null }.Where(x => x is not null)));
        lines.Add(new("spends", "Spends", $"The server's model access, through CoWork's gateway, counted per thread{(capText.Count == 0 ? "" : ": " + string.Join(", ", capText) + ", then it stops and a lead can raise it")}. No key is ever in the sandbox."));
        // Memory ("the harnesses' own memory", ideas/memory): the runner turns the harness's own memory off in a sandbox by its profile; an image of the team's own runs a
        // harness CoWork doesn't know, whose memory (if any) stays on the thread's volume
        var ownMemory = HarnessProfiles.Of(agent.HarnessProfile, agent.Image).OwnImage
            ? "If the harness in its image keeps a memory of its own, it stays on that thread's volume and never reaches another thread."
            : "The harness's own memory is off, so nothing it remembers by itself reaches another thread.";
        lines.Add(new("remembers", "Remembers", $"Each thread's volume on its pool: the copy of the repository and the harness's session, kept when the sandbox stops. {ownMemory}"));
        lines.Add(new("stops", "Stops", $"When its turn ends; after {Duration(idleSeconds)} idle the sandbox stops and its volume stays, so the next message picks up where it left off. Agent-to-agent turns stop after 3 without a person."));
        return new
        {
            project = new { id = project.Id, name = project.Name },
            agent = new { id = agent.Id, handle = agent.Handle, displayName = agent.DisplayName, about = agent.About ?? "", ownerId = agent.OwnerId, ownerName, runnerHost = (string?)null, online = pools.Count > 0,
                harnessCommand = System.Text.Json.JsonSerializer.Deserialize<string[]>(agent.HarnessCommand ?? "[]"), placement = agent.Placement, image = agent.Image, model = agent.Model },
            takesWorkFrom,
            inProject = c.ExecuteScalar<int>("SELECT COUNT(*) FROM project_agents WHERE project_id=@p AND agent_id=@a", new { p = project.Id, a = agent.Id }) > 0,
            sandboxed = true,
            lines,
            warning = "",
            note = $"Each thread gets its own sandbox on {where}. Model keys stay in CoWork's gateway; the sandbox never holds them.",
        };
    }

    public static string Duration(int seconds) => seconds % 3600 == 0 && seconds >= 3600 ? $"{seconds / 3600} hour{(seconds == 3600 ? "" : "s")}"
        : seconds % 60 == 0 && seconds >= 60 ? $"{seconds / 60} minute{(seconds == 60 ? "" : "s")}" : $"{seconds} seconds";
}
