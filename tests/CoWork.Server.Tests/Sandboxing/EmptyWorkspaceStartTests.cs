using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A team agent's sandbox for a project with no repository: its starting rows say there is no repository, and once the sandbox runs,
/// that it made an empty workspace.</summary>
public class EmptyWorkspaceStartTests
{
    const string NoRepository = "No repository: add one in the project's settings to give researcher something to work on.";

    /// <summary>The researcher team agent (see <see cref="TeamAgentWorld"/>) enabled in the project "Research", which has #research and no
    /// repository; Rosa asked researcher there and the pool was asked to create the thread's sandbox.</summary>
    static async Task<(TeamAgentWorld W, long Root, CreateSandbox Create)> RosaAskedInAProjectWithNoRepository()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var made = await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Research", about = "Questions", memberIds = new[] { w.Rosa.Id }, channels = new[] { new { name = "research", kind = "text" } } });
        made.EnsureSuccessStatusCode();
        var project = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{w.ResearcherId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        var research = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='research'");
        var root = (await w.Rosa.Post(research, "@researcher what is a good refund policy?")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        return (w, root, create);
    }

    /// <summary>The text of the starting card's workspace row.</summary>
    static string WorkspaceRow(TestApp app, long root) =>
        app.Sql().ExecuteScalar<string>("SELECT json_extract(meta,'$.steps[2].text') FROM posts WHERE thread_id=@root AND kind='sandbox'", new { root })!;

    [Fact]
    public async Task StartingRows_ForAProjectWithNoRepository_SayThereIsNoRepository()
    {
        var (w, root, _) = await RosaAskedInAProjectWithNoRepository();
        await using var _w = w;

        var row = WorkspaceRow(w.App, root);

        Assert.Equal(NoRepository, row);
    }

    [Fact]
    public async Task StartingRows_ForAProjectWithNoRepository_SayAnEmptyWorkspaceWasMadeOnceTheSandboxRuns()
    {
        var (w, root, create) = await RosaAskedInAProjectWithNoRepository();
        await using var _w = w;

        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);

        await Wait.Until(() => WorkspaceRow(w.App, root).StartsWith("Made an empty workspace."), "the started card");
        Assert.Equal("Made an empty workspace. No repository: add one in the project's settings to give researcher something to work on.", WorkspaceRow(w.App, root));
    }
}
