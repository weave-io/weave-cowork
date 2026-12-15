using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>
/// A project's tools: a lead picks teams from the company's Linear for the project, read by default, and may let agents write to one. They are
/// the project's standing access for tools. A contributor sees them and can't change them; a project has no accounts of its own.
/// </summary>
public class ProjectToolsTests
{
    [Fact]
    public async Task AddTool_ByALead_RecordsProjectToolAddedForReadingOnTheProjectsStream()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();

        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        var added = Assert.Single(w.App.Events("ProjectToolAdded"));
        Assert.Equal(($"project-{w.W.ProjectId}", "team-checkout", "Checkout", "LUM", false),
            (added.StreamId, added.Str("resource"), added.Str("name"), added.Str("key"), added.Bool("writes")));
    }

    [Fact]
    public async Task AddTool_ByAContributor_IsRefused()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();

        var r = await w.AddTool(w.W.Rosa, "LUM");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task AddTool_ATeamTheConnectionDoesNotReach_IsRefused()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();

        var r = await w.W.Alex.Http.PostAsJsonAsync($"/api/projects/{w.W.ProjectId}/tools", new { connectionId = w.ConnectionId, resource = "team-somewhere-else" });

        Assert.Equal("Linear · Lumen Labs doesn't reach that team.", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AddTool_TheSameTeamTwice_RecordsItOnce()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        Assert.Single(w.App.Events("ProjectToolAdded"));
    }

    [Fact]
    public async Task AgentsMayWrite_TurnedOnByALead_RecordsProjectToolWritesChanged()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        (await w.AgentsMayWrite(w.W.Alex, "LUM", true)).EnsureSuccessStatusCode();

        Assert.True(Assert.Single(w.App.Events("ProjectToolWritesChanged")).Bool("writes"));
    }

    [Fact]
    public async Task AgentsMayWrite_ByAContributor_IsRefused()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        var r = await w.AgentsMayWrite(w.W.Rosa, "LUM", true);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task RemoveTool_ByALead_TakesItOutOfTheProjectsTools()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        (await w.RemoveTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        Assert.Equal(0, (await w.Tools(w.W.Alex)).GetProperty("tools").GetArrayLength());
    }

    [Fact]
    public async Task Tools_AsAContributor_ShowsTheTeamReadAndThatSheCannotChangeIt()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        var card = await w.Tools(w.W.Rosa);

        var tool = Assert.Single(card.GetProperty("tools").EnumerateArray());
        Assert.Equal((false, "Linear", "Checkout", "team", false, "Lumen Labs' Linear"),
            (card.GetProperty("canEdit").GetBoolean(), tool.GetProperty("kindName").GetString(), tool.GetProperty("name").GetString(), tool.GetProperty("noun").GetString(),
             tool.GetProperty("writes").GetBoolean(), tool.GetProperty("through").GetString()));
    }

    [Fact]
    public async Task Available_ForALead_ListsEveryTeamOfTheCompanysLinearAndWhichTheProjectHas()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        var tools = (await w.Available(w.W.Alex)).GetProperty("tools").EnumerateArray().Where(t => !t.GetProperty("accountWide").GetBoolean())
            .Select(t => (t.GetProperty("key").GetString(), t.GetProperty("inProject").GetBoolean())).ToList();

        Assert.Equal([("LUM", true), ("GRO", false), ("PAY", false)], tools.OrderBy(t => t.Item2 ? 0 : 1).ThenBy(t => t.Item1));
    }

    [Fact]
    public async Task Disconnect_TheCompanysLinear_TakesItsTeamsOutOfTheProjectsTools()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        (await w.W.Alex.Http.DeleteAsync($"/api/connections/{w.ConnectionId}")).EnsureSuccessStatusCode();

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM standing_tools"));
    }

    [Fact]
    public async Task ConnectionsDialog_WithATeamInAProject_SaysTheProjectUsesIt()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddTool(w.W.Alex, "LUM")).EnsureSuccessStatusCode();

        var dialog = await w.W.Alex.Http.GetFromJsonAsync<JsonElement>("/api/connections");

        var project = Assert.Single(dialog.GetProperty("projects").EnumerateArray());
        Assert.Contains("Linear's Checkout team", project.GetProperty("resources").EnumerateArray().Select(r => r.GetString()));
    }
}
