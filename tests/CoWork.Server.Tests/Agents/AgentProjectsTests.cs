using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Server.Tests.Projects;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// An agent's projects, for its page in Settings: each project it's enabled in, with its boundary there. An admin and the agent's owner see
/// every one; anyone else only the projects they're in. Checkout app has Alex (admin, lead), Rosa and Sam; Jo is outside it.
/// </summary>
public class AgentProjectsTests
{
    static Task<JsonElement> ProjectsOf(Person who, long agentId) => who.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{agentId}/projects");

    static IEnumerable<string?> Names(JsonElement projects) => projects.EnumerateArray().Select(p => p.GetProperty("name").GetString());

    /// <summary>Jo's personal agent scribe, which Alex, an admin, enabled in Checkout app, a project Jo isn't in.</summary>
    static async Task<(ProjectWorld W, FakeRunner Scribe)> JosScribeInCheckoutApp()
    {
        var w = await ProjectWorld.CheckoutApp();
        var scribe = await FakeRunner.Enrol(w.App, w.Jo, "scribe");
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.Project}/agents/{scribe.AgentId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return (w, scribe);
    }

    [Fact]
    public async Task Projects_ForAnAdmin_ListTheProjectTheAgentIsEnabledIn()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var projects = await ProjectsOf(w.Alex, w.Reviewer.AgentId);

        Assert.Equal(new[] { "Checkout app" }, Names(projects));
    }

    [Fact]
    public async Task Projects_GiveTheAgentsBoundaryInEachProject()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var projects = await ProjectsOf(w.Alex, w.Reviewer.AgentId);

        Assert.Equal("Anyone in Checkout app: Alex, Rosa and Sam.", AgentBoundaryTests.Line(projects[0].GetProperty("boundary"), "takesWorkFrom"));
    }

    [Fact]
    public async Task Projects_SayWhoTheAgentTakesWorkFromInEachProject()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "owner");

        var projects = await ProjectsOf(w.Alex, w.Reviewer.AgentId);

        Assert.Equal("owner", projects[0].GetProperty("takesWorkFrom").GetString());
    }

    [Fact]
    public async Task Projects_SayWhoLeadsEachProject()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var projects = await ProjectsOf(w.Rosa, w.Reviewer.AgentId);

        Assert.Equal(new[] { "Alex" }, projects[0].GetProperty("leads").EnumerateArray().Select(l => l.GetString()));
    }

    [Fact]
    public async Task Projects_ForAPersonInTheProject_ListIt()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var projects = await ProjectsOf(w.Sam, w.Reviewer.AgentId);

        Assert.Equal(new[] { "Checkout app" }, Names(projects));
    }

    [Fact]
    public async Task Projects_ForAPersonOutsideTheProject_LeaveItOut()
    {
        await using var w = await ProjectWorld.CheckoutApp(reviewerTakesWorkFrom: "members");

        var projects = await ProjectsOf(w.Jo, w.Reviewer.AgentId);

        Assert.Empty(projects.EnumerateArray());
    }

    [Fact]
    public async Task Projects_ForTheAgentsOwner_IncludeAProjectTheOwnerIsntIn()
    {
        var (w, scribe) = await JosScribeInCheckoutApp();
        await using var _ = w; await using var __ = scribe;

        var projects = await ProjectsOf(w.Jo, scribe.AgentId);

        Assert.Equal(new[] { "Checkout app" }, Names(projects));
    }

    [Fact]
    public async Task Projects_OfAnAgentNotEnabledAnywhere_AreEmpty()
    {
        await using var w = await ProjectWorld.CheckoutApp();

        var projects = await ProjectsOf(w.Alex, w.Reviewer.AgentId);

        Assert.Empty(projects.EnumerateArray());
    }

    [Fact]
    public async Task Projects_OfAPerson_AreNotFound()
    {
        await using var w = await ProjectWorld.CheckoutApp();

        var r = await w.Alex.Http.GetAsync($"/api/agents/{w.Rosa.Id}/projects");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
