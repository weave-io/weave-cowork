using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Projects;

/// <summary>Enable canvas package: a lead turns an installed canvas package on or off for their project (CanvasPackageEnabled,
/// CanvasPackageDisabled, in project-{id}), and the project's Canvas kinds change with it. A package that ships with CoWork is on until a lead
/// turns it off; one an admin installed is off until a lead turns it on.</summary>
public class EnableCanvasPackageTests
{
    /// <summary>Checkout app, with Alex (an admin) having installed Board, and Sam made a lead (Rosa stays a contributor).</summary>
    static async Task<TeamAgentWorld> BoardInstalledAndSamALead()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await Install(w.Alex, ABoard())).EnsureSuccessStatusCode();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/members/{w.Sam.Id}", new { role = "lead" })).EnsureSuccessStatusCode();
        return w;
    }

    static Task<HttpResponseMessage> Choose(TeamAgentWorld w, Person who, string package, bool enabled) =>
        who.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/canvas-packages/{package}", new { enabled });

    static async Task<IReadOnlyList<string?>> KindsIn(TeamAgentWorld w) =>
        (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/canvas-kinds?projectId={w.ProjectId}")).EnumerateArray().Select(k => k.GetProperty("id").GetString()).ToList();

    static IReadOnlyList<string> ProjectEvents(TeamAgentWorld w) =>
        w.App.Sql().Query<string>("SELECT type FROM events WHERE stream_id=@s AND type LIKE 'CanvasPackage%' ORDER BY version", new { s = $"project-{w.ProjectId}" }).ToList();

    [Fact]
    public async Task Enable_ByALead_RecordsCanvasPackageEnabledInTheProjectsStream()
    {
        await using var w = await BoardInstalledAndSamALead();

        (await Choose(w, w.Sam, "board", enabled: true)).EnsureSuccessStatusCode();

        Assert.Equal(["CanvasPackageEnabled"], ProjectEvents(w));
    }

    [Fact]
    public async Task Enable_ByAContributor_IsForbiddenAndRecordsNothing()
    {
        await using var w = await BoardInstalledAndSamALead();

        var res = await Choose(w, w.Rosa, "board", enabled: true);

        Assert.Equal((HttpStatusCode.Forbidden, 0), (res.StatusCode, ProjectEvents(w).Count));
    }

    [Fact]
    public async Task AnInstalledPackage_NobodyTurnedOn_IsntInTheProjectsKinds()
    {
        await using var w = await BoardInstalledAndSamALead();

        Assert.DoesNotContain("board", await KindsIn(w));
    }

    [Fact]
    public async Task Enable_AnInstalledPackage_PutsItsKindInTheProjectsKinds()
    {
        await using var w = await BoardInstalledAndSamALead();

        (await Choose(w, w.Sam, "board", enabled: true)).EnsureSuccessStatusCode();

        Assert.Contains("board", await KindsIn(w));
    }

    [Fact]
    public async Task Disable_APackageThatShipsWithCoWork_TakesItOutOfTheProjectsKinds()
    {
        await using var w = await BoardInstalledAndSamALead();

        (await Choose(w, w.Sam, "plan", enabled: false)).EnsureSuccessStatusCode();

        Assert.DoesNotContain("plan", await KindsIn(w));
    }

    [Fact]
    public async Task Disable_APackageThatShipsWithCoWork_RecordsCanvasPackageDisabled()
    {
        await using var w = await BoardInstalledAndSamALead();

        (await Choose(w, w.Sam, "plan", enabled: false)).EnsureSuccessStatusCode();

        Assert.Equal(["CanvasPackageDisabled"], ProjectEvents(w));
    }

    [Fact]
    public async Task Enable_APackageThatsOnAlready_RecordsNothing()
    {
        await using var w = await BoardInstalledAndSamALead();

        (await Choose(w, w.Sam, "plan", enabled: true)).EnsureSuccessStatusCode();

        Assert.Empty(ProjectEvents(w));
    }

    [Fact]
    public async Task Enable_APackageNobodyInstalled_IsNotFound()
    {
        await using var w = await BoardInstalledAndSamALead();

        var res = await Choose(w, w.Sam, "gantt", enabled: true);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task RemovingAPackage_TakesItOutOfAProjectThatHadItOn()
    {
        await using var w = await BoardInstalledAndSamALead();
        (await Choose(w, w.Sam, "board", enabled: true)).EnsureSuccessStatusCode();

        (await Remove(w.Alex)).EnsureSuccessStatusCode();

        Assert.DoesNotContain("board", await KindsIn(w));
    }

    [Fact]
    public async Task ProjectCanvases_ForAContributor_SayTheyCantChangeThem()
    {
        await using var w = await BoardInstalledAndSamALead();

        var canvases = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}/canvases");

        Assert.False(canvases.GetProperty("canChange").GetBoolean());
    }

    [Fact]
    public async Task ProjectCanvases_ListEachPackageWithWhetherItsOnHere()
    {
        await using var w = await BoardInstalledAndSamALead();

        var canvases = await w.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}/canvases");

        Assert.Equal([("diagram", true), ("plan", true), ("board", false)], canvases.GetProperty("packages").EnumerateArray()
            .Select(p => (p.GetProperty("id").GetString(), p.GetProperty("enabled").GetBoolean())));
    }
}
