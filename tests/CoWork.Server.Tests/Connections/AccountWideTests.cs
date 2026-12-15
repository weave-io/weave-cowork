using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// A tool connection's account-wide resource (decided 15 December 2026, ideas/connection-packages): what names no team (Linear's projects,
/// documents and people) is one more resource a lead gives a project, read only. A call that names no team is placed there: with it, a read
/// goes through without asking; without it, the read asks; a write there always asks, and can't be allowed for the project. Projects that had
/// tools before it existed get it once.
/// </summary>
public class AccountWideTests
{
    static async Task<(ToolsWorld W, ResearcherThread T)> RosasThread(bool accountWide)
    {
        var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await w.CheckoutTeamInTheProject();
        if (accountWide) (await w.AddAccountWide(w.W.Alex)).EnsureSuccessStatusCode();
        return (w, await w.ThreadStartedBy(x => x.Rosa));
    }

    [Fact]
    public async Task Available_ForALead_ListsTheConnectionsAccountWideBesideItsTeams()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();

        var available = (await w.Available(w.W.Alex)).GetProperty("tools").EnumerateArray();

        var wide = Assert.Single(available, t => t.GetProperty("accountWide").GetBoolean());
        Assert.Equal(("account-wide", "projects, documents, initiatives, people and notifications: what names no team"),
            (wide.GetProperty("resource").GetString(), wide.GetProperty("says").GetString()));
    }

    [Fact]
    public async Task AgentsMayWrite_ToAccountWide_IsRefused()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        (await w.AddAccountWide(w.W.Alex)).EnsureSuccessStatusCode();

        var r = await w.W.Alex.Http.PutAsJsonAsync($"/api/projects/{w.W.ProjectId}/tools/{w.ConnectionId}/account-wide/writes", new { writes = true });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Call_ReadingWhatNamesNoTeam_WithAccountWide_GoesThroughWithoutAsking()
    {
        var (w, t) = await RosasThread(accountWide: true);
        await using var _ = w;

        var (text, error) = await w.CallTool(t, "list_projects", new { });

        Assert.Equal((false, true, 0), (error, text.Contains("Refunds"), w.App.Events("PermissionRequested").Count));
    }

    [Fact]
    public async Task Call_ReadingWhatNamesNoTeam_WithAccountWide_IsRecordedAgainstAccountWide()
    {
        var (w, t) = await RosasThread(accountWide: true);
        await using var _ = w;

        await w.CallTool(t, "list_projects", new { });

        var called = Assert.Single(w.App.Events("OutsideToolCalled"));
        Assert.Equal("account-wide", called.Data.GetProperty("resources")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task Call_ReadingWhatNamesNoTeam_WithoutAccountWide_AsksForIt()
    {
        var (w, t) = await RosasThread(accountWide: false);
        await using var _ = w;

        await w.CallTool(t, "list_projects", new { });

        var requested = Assert.Single(w.App.Events("AccessRequested"));
        Assert.Equal(("account-wide", "read"), (requested.Str("resource"), requested.Str("level")));
    }

    [Fact]
    public async Task Call_ReadingWhatNamesNoTeam_WithoutAccountWide_SendsNothingToLinear()
    {
        var (w, t) = await RosasThread(accountWide: false);
        await using var _ = w;

        await w.CallTool(t, "list_projects", new { });

        Assert.DoesNotContain(w.Linear.Calls, c => c.Tool == "list_projects");
    }

    [Fact]
    public async Task Call_WritingWhatNamesNoTeam_WithAccountWide_AsksWhoeverStartedTheThread()
    {
        var (w, t) = await RosasThread(accountWide: true);
        await using var _ = w;

        await w.CallTool(t, "save_project", new { name = "Refunds per line" });

        var ask = Assert.Single(w.App.Events("PermissionRequested"));
        Assert.Equal(w.W.Rosa.Id, ask.Long("ownerId"));
    }

    [Fact]
    public async Task Ask_ForAWriteToAccountWide_CannotBeAllowedForTheProject()
    {
        var (w, t) = await RosasThread(accountWide: true);
        await using var _ = w;

        await w.CallTool(t, "save_project", new { name = "Refunds per line" });

        var ask = Assert.Single(w.App.Events("PermissionRequested"));
        Assert.Equal(["task", "deny"], ask.Data.GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetString()).ToList());
    }

    [Fact]
    public async Task GiveAccountWideToProjectsWithTools_AProjectWithLinearsCheckoutTeam_GetsLinearAccountWideToRead()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await w.CheckoutTeamInTheProject();

        ProjectTools.GiveAccountWideToProjectsWithTools((IEventStore)w.App.Services.GetService(typeof(IEventStore))!, (ConnectionKinds)w.App.Services.GetService(typeof(ConnectionKinds))!);

        Assert.Equal(0L, w.App.Sql().QuerySingle<long>("SELECT writes FROM standing_tools WHERE project_id=@p AND resource='account-wide'", new { p = w.W.ProjectId }));
    }

    [Fact]
    public async Task GiveAccountWideToProjectsWithTools_AProjectThatHasItAlready_GetsNothingMore()
    {
        await using var w = await ToolsWorld.ResearcherWithLumenLabsOnLinear();
        await w.CheckoutTeamInTheProject();
        (await w.AddAccountWide(w.W.Alex)).EnsureSuccessStatusCode();

        ProjectTools.GiveAccountWideToProjectsWithTools((IEventStore)w.App.Services.GetService(typeof(IEventStore))!, (ConnectionKinds)w.App.Services.GetService(typeof(ConnectionKinds))!);

        Assert.Single(w.App.Events("ProjectToolAdded"), e => e.Str("resource") == "account-wide");
    }
}
