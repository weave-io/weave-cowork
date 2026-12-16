using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Projects;

/// <summary>
/// A team agent enabled in a project, like any agent, with its own boundary: a sandbox per thread, the model gateway, and asks that go to
/// whoever started the thread.
/// </summary>
public class TeamAgentInProjectTests
{
    static async Task<JsonElement> BoundaryOfTheResearcher(TeamAgentWorld w) =>
        await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}/agents/{w.ResearcherId}/boundary");

    static Dictionary<string, string> LinesOf(JsonElement boundary) =>
        boundary.GetProperty("lines").EnumerateArray().ToDictionary(l => l.GetProperty("key").GetString()!, l => l.GetProperty("text").GetString()!);

    [Fact]
    public async Task Boundary_OfATeamAgent_SaysItIsSandboxed()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.True(b.GetProperty("sandboxed").GetBoolean());
    }

    [Fact]
    public async Task Boundary_OfATeamAgent_HasItsLinesInOrder()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.Equal(new[] { "sees", "takesWorkFrom", "worksOn", "reaches", "asks", "spends", "remembers", "stops" }, LinesOf(b).Keys);
    }

    [Fact]
    public async Task Boundary_OfATeamAgent_SaysAsksGoToWhoeverStartedTheThreadThenALead()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.StartsWith("Whoever started the thread; Alex if they haven't answered in 30 minutes.", LinesOf(b)["asks"]);
    }

    [Fact]
    public async Task Boundary_OfATeamAgent_SaysThePoolKeepsAMirrorOfTheRepository()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.Contains("pool-01 keeps a mirror", LinesOf(b)["worksOn"]);
    }

    [Fact]
    public async Task Boundary_OfATeamAgent_SaysItSpendsThroughTheGateway()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.Contains("gateway", LinesOf(b)["spends"]);
    }

    [Fact]
    public async Task Boundary_OfATeamAgent_SaysItsHarnesssOwnMemoryIsOff()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var b = await BoundaryOfTheResearcher(w);

        Assert.EndsWith("The harness's own memory is off, so nothing it remembers by itself reaches another thread.", LinesOf(b)["remembers"]);
    }

    [Fact]
    public async Task Boundary_OfATeamAgentOnItsOwnImage_SaysWhatItsHarnessRemembersStaysOnTheThreadsVolume()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var scout = await ATeamAgentOnItsOwnImageIn(w);

        var b = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}/agents/{scout}/boundary");

        Assert.EndsWith("If the harness in its image keeps a memory of its own, it stays on that thread's volume and never reaches another thread.", LinesOf(b)["remembers"]);
    }

    /// <summary>scout: a team agent Alex makes from Lumen Labs' own image, whose harness CoWork doesn't know.</summary>
    static async Task<long> ATeamAgentOnItsOwnImageIn(TeamAgentWorld w)
    {
        var made = await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "scout", about = "Lumen Labs' own harness", instructions = "Be brief.", harnessCommand = "lumen-agent acp",
            placement = "pool", image = "registry.lumen.example/scout:3", model = "claude-haiku-4.5" });
        made.EnsureSuccessStatusCode();
        return (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();
    }

    [Fact]
    public async Task ProjectSettings_ListTheTeamAgentAsSandboxedOnAPool()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}");

        var row = settings.GetProperty("agents")[0];
        Assert.Equal(("pool", true), (row.GetProperty("placement").GetString(), row.GetProperty("sandboxed").GetBoolean()));
    }
}
