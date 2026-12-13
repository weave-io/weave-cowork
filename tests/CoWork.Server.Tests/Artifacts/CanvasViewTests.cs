using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Canvas state as the app reads it (GET /api/canvases/{id}): the canvas at a version, and its versions. It's read in several queries, so
/// a change that commits while it's read shows on all of it or on none of it.</summary>
public class CanvasViewTests
{
    [Fact]
    public async Task Canvas_WhenATickCommitsWhileItIsRead_ListsNoVersionPastItsLatest()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        using var c = AConnectionOnWhichSamTicksBeforeTheVersionsAreRead(t, step: 2, ifVersion: 1);

        var plan = View(t, c);

        Assert.Equal(plan.GetProperty("latest").GetInt32(), plan.GetProperty("versions")[0].GetProperty("version").GetInt32());
    }

    static JsonElement View(ResearcherThread t, Microsoft.Data.Sqlite.SqliteConnection c)
    {
        var s = t.W.App.Services;
        var view = CanvasApi.View(c, Q1Launch, t.W.Sam.Id, null, s.GetRequiredService<CanvasRegistry>(), s.GetRequiredService<CanvasFrames>());
        return JsonSerializer.SerializeToElement(view, JsonSerializerOptions.Web);
    }
}
