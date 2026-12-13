using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Change canvas state, through PATCH /api/canvases/{id}/state: a JSON Patch against the version the person read, by whoever may see the
/// thread, as them. A stale version, a patch that breaks the kind's state schema or its size limit changes nothing and records nothing.</summary>
public class ChangeCanvasStateTests
{
    static int Changes(ResearcherThread t) => t.W.App.Events("CanvasStateChanged").Count;

    [Fact]
    public async Task Tick_AgainstTheLatestVersion_RecordsTheNextVersionByThePerson()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var e = Assert.Single(t.W.App.Events("CanvasStateChanged"));
        Assert.Equal(("canvas-1", 2, t.W.Rosa.Id), (e.StreamId, e.Version, e.ActorId));
    }

    [Fact]
    public async Task Tick_ChangesTheStateEveryoneReads()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var plan = await Canvas(t.W.Sam);
        Assert.Equal((2, true), (plan.GetProperty("version").GetInt32(), Done(plan, 1)));
    }

    [Fact]
    public async Task Tick_AgainstAStaleVersion_IsAConflictAndRecordsNothing()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var stale = await Tick(t.W.Sam, step: 2, ifVersion: 1);

        Assert.Equal((HttpStatusCode.Conflict, 2, 1), (stale.StatusCode, (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32(), Changes(t)));
    }

    [Fact]
    public async Task Patch_ThatBreaksThePlansSchema_IsRefusedAndRecordsNothing()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var res = await Patch(t.W.Rosa, new[] { new { op = "replace", path = "/steps/1/done", value = "yes" } }, ifVersion: 1);

        Assert.Equal((HttpStatusCode.BadRequest, "That isn't a state a plan can have: /steps/1/done: should be a boolean.", 0),
            (res.StatusCode, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), Changes(t)));
    }

    [Fact]
    public async Task Patch_ThatMakesTheStateTooBig_IsRefused()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var receipts = string.Concat(Enumerable.Repeat("🧾", 300));          // 300 characters, a dozen bytes each as stored
        var many = Enumerable.Range(0, 97).Select(i => new { op = "add", path = "/steps/-", value = new { text = receipts, done = false } }).ToArray();

        var res = await Patch(t.W.Rosa, many, ifVersion: 1);

        Assert.Equal((HttpStatusCode.BadRequest, 0), (res.StatusCode, Changes(t)));
        Assert.EndsWith("a plan holds at most 64 KB.", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Patch_ToAStepThatIsntThere_SaysWhy()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var res = await Tick(t.W.Rosa, step: 7, ifVersion: 1);

        Assert.Equal("Operation 0 (replace /steps/7/done): the list has 3 items, so there's no item 7.", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Tick_ByAPersonWhoCantSeeTheThread_IsNotFound()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var lee = await t.W.App.Join(t.W.Alex, "lee", "Lee");          // not in Checkout app

        var res = await Tick(lee, step: 1, ifVersion: 1);

        Assert.Equal((HttpStatusCode.NotFound, 0), (res.StatusCode, Changes(t)));
    }

    [Fact]
    public async Task Read_ByAPersonWhoCantSeeTheThread_IsNotFound()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var lee = await t.W.App.Join(t.W.Alex, "lee", "Lee");

        Assert.Equal(HttpStatusCode.NotFound, (await lee.Http.GetAsync("/api/canvases/1")).StatusCode);
    }

    [Fact]
    public async Task Read_AnOlderVersion_IsItsStateThenAndReadOnly()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var v1 = await Canvas(t.W.Sam, version: 1);

        Assert.Equal((1, 2, false, false), (v1.GetProperty("version").GetInt32(), v1.GetProperty("latest").GetInt32(), Done(v1, 1), v1.GetProperty("can").GetProperty("write").GetBoolean()));
    }

    [Fact]
    public async Task Read_TheVersions_SayWhoMadeEach()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var versions = (await Canvas(t.W.Sam)).GetProperty("versions").EnumerateArray().Select(v => (v.GetProperty("version").GetInt32(), v.GetProperty("by").GetInt64())).ToList();

        Assert.Equal([(2, t.W.Rosa.Id), (1, t.W.ResearcherId)], versions);
    }

    [Fact]
    public async Task Close_ThePlan_KeepsItReadableButNotWritable()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        (await t.W.Sam.Http.DeleteAsync("/api/canvases/1")).EnsureSuccessStatusCode();

        var plan = await Canvas(t.W.Rosa);
        Assert.Equal(("closed", false, HttpStatusCode.BadRequest), (plan.GetProperty("status").GetString(), plan.GetProperty("can").GetProperty("write").GetBoolean(), (await Tick(t.W.Rosa, 1, ifVersion: 2)).StatusCode));
    }

    [Fact]
    public async Task Write_ByTheAgentAgainstAStaleVersion_TellsItTheVersionNow()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_write", new { canvasId = 1, ifVersion = 1, patch = new[] { new { op = "replace", path = "/steps/2/done", value = true } } });

        Assert.Equal((true, "\"Q1 launch\" is at version 2 now, not 1: someone changed it since. Read it again and make the change against version 2."), (error, text));
    }

    [Fact]
    public async Task Write_ByTheAgent_RecordsTheNextVersionForWhoeverStartedTheThread()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_write", new { canvasId = 1, ifVersion = 1, patch = new[] { new { op = "replace", path = "/steps/2/done", value = true } } });

        var e = Assert.Single(t.W.App.Events("CanvasStateChanged"));
        Assert.Equal((false, 2, t.W.ResearcherId, t.W.Rosa.Id), (error, e.Version, e.ActorId, e.OnBehalfOf));
    }
}
