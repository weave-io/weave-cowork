using System.Net;
using System.Net.Http.Json;
using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>"Start threads with it", a project repository's setting: on (as before), a thread's workspace starts with the repository; off, it
/// starts empty, and the agent clones the repository through the git proxy when it needs it. Leads and admins change it.</summary>
public class StartThreadsWithItTests
{
    static long Repository(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<long>("SELECT id FROM workspaces WHERE project_id=@p AND kind='repository'", new { p = w.ProjectId });

    static Task<HttpResponseMessage> SetStart(TeamAgentWorld w, Person who, bool on) =>
        who.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/folders/{Repository(w)}/start", new { startsThreads = on });

    [Fact]
    public async Task NewThread_InAProjectWhoseRepositoryStartsThreads_StartsWithTheRepository()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, create) = await w.Ask(w.Rosa, "@researcher fix the refund rounding");

        Assert.Equal("repository", create.Spec.Workspace.Kind);
    }

    [Fact]
    public async Task NewThread_InAProjectWhoseRepositoryDoesNotStartThreads_StartsWithAnEmptyWorkspace()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await SetStart(w, w.Alex, false)).EnsureSuccessStatusCode();

        var (thread, create) = await w.Ask(w.Rosa, "@researcher fix the refund rounding");

        Assert.Equal(("none", $"cowork/fix-the-refund-rounding-{thread}"), (create.Spec.Workspace.Kind, create.Spec.Workspace.Branch));
    }

    [Fact]
    public async Task SetStart_ByAContributor_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var r = await SetStart(w, w.Rosa, false);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task SetStart_ByALead_IsRecordedAsTheProjectsOwnEvent()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        (await SetStart(w, w.Alex, false)).EnsureSuccessStatusCode();

        var changed = Assert.Single(w.App.Events("RepositoryStartChanged"));
        Assert.Equal(($"project-{w.ProjectId}", false), (changed.StreamId, changed.Bool("startsThreads")));
    }
}
