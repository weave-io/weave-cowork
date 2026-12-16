using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>An agent's boundary in a project: sentences, made from the real data, that say what it may do. The dialog previews it before the
/// agent is added. reviewer is Alex's personal agent, its runner on testbox.</summary>
public class AgentBoundaryTests
{
    public static string Line(JsonElement boundary, string key) =>
        boundary.GetProperty("lines").EnumerateArray().First(l => l.GetProperty("key").GetString() == key).GetProperty("text").GetString()!;

    static Task<JsonElement> Boundary(Person who, ProjectWorld w, string query = "") =>
        who.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.Project}/agents/{w.Reviewer.AgentId}/boundary{query}");

    /// <summary>The boundary before reviewer is added to Checkout app: the dialog's preview.</summary>
    static async Task<(ProjectWorld W, JsonElement Preview)> APreview()
    {
        var w = await ProjectWorld.CheckoutApp(standup: true);
        return (w, await Boundary(w.Alex, w));
    }

    [Fact]
    public async Task Boundary_BeforeTheAgentIsAdded_SaysItIsNotInTheProject()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.False(preview.GetProperty("inProject").GetBoolean());
    }

    [Fact]
    public async Task Boundary_OfAPersonalAgent_WarnsItRunsUnsandboxedOnItsMachine()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Equal("Runs unsandboxed on testbox. It can read and change anything the runner's account can there. Threads show this to everyone.", preview.GetProperty("warning").GetString());
    }

    [Fact]
    public async Task Boundary_SaysEachOfItsLinesInOrder()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Equal(new[] { "sees", "takesWorkFrom", "worksOn", "reaches", "asks", "spends", "remembers", "stops" },
            preview.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("key").GetString()));
    }

    [Fact]
    public async Task Boundary_SaysWhichChannelsTheAgentSees()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Equal("Checkout app's channels (#checkout-app and 🔊 checkout-standup) and the threads it's in. Not other projects or channels.", Line(preview, "sees"));
    }

    [Fact]
    public async Task Boundary_ForTheMembersGrant_SaysItTakesWorkFromAnyoneInTheProject()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Equal("Anyone in Checkout app: Alex, Rosa and Sam.", Line(preview, "takesWorkFrom"));
    }

    [Fact]
    public async Task Boundary_SaysWhichRepositoryTheAgentWorksOnAndWhere()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.StartsWith("`app` (`/srv/git/checkout-app.git`, branch `main`), cloned on testbox, in a worktree per thread", Line(preview, "worksOn"));
    }

    [Fact]
    public async Task Boundary_OfAPersonalAgent_SaysItsOwnerAnswersItsAsks()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Equal("Alex, its owner, whenever the harness asks permission. Everyone else sees that it's waiting for Alex.", Line(preview, "asks"));
    }

    [Fact]
    public async Task Boundary_SaysWhereTheAgentRemembers()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.Contains("A data folder of its own for Checkout app on testbox", Line(preview, "remembers"));
    }

    [Fact]
    public async Task Boundary_OfAPersonalAgent_SaysItsHarnessMayKeepAMemoryOutsideCoWork()
    {
        var (w, preview) = await APreview();
        await using var _ = w;

        Assert.EndsWith("Its harness may also keep a memory of its own on testbox, outside CoWork: nobody in CoWork can see it or make it forget.", Line(preview, "remembers"));
    }

    [Fact]
    public async Task Boundary_PreviewingTheOwnerOnlyGrant_SaysOnlyItsOwner()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true);

        var ownerOnly = await Boundary(w.Alex, w, "?takesWorkFrom=owner");

        Assert.StartsWith("Only Alex.", Line(ownerOnly, "takesWorkFrom"));
    }

    [Fact]
    public async Task Boundary_OnceTheAgentIsAdded_SaysItIsInTheProject()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true, reviewerTakesWorkFrom: "members");

        var added = await Boundary(w.Rosa, w);

        Assert.True(added.GetProperty("inProject").GetBoolean());
    }

    [Fact]
    public async Task Boundary_OfAnAgentAlsoInAChannelOutsideTheProject_SaysWhichOne()
    {
        await using var w = await ProjectWorld.CheckoutApp(standup: true, reviewerTakesWorkFrom: "members");
        var general = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'");
        (await w.Alex.Http.PutAsync($"/api/channels/{general}/members/{w.Reviewer.AgentId}", null)).EnsureSuccessStatusCode();

        var added = await Boundary(w.Rosa, w);

        Assert.EndsWith("Outside this project, only #general, where it was added.", Line(added, "sees"));
    }
}
