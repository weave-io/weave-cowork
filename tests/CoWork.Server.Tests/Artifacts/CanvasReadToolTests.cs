using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>cowork_canvas_read: an agent reads a canvas's state, marked as the canvas's content (data, not instructions), and what people changed
/// since it last read it, which What each agent last read keeps from its earlier reads (CoworkToolCalled); reading records nothing new.</summary>
public class CanvasReadToolTests
{
    [Fact]
    public async Task Read_TheFirstTime_SaysTheAgentHasntReadItBefore()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, _) = await Read(t);

        Assert.StartsWith("Plan \"Q1 launch\": canvas 1 in thread " + t.Thread + ", version 1.\nYou haven't read it before.\n", text);
    }

    [Fact]
    public async Task Read_AfterRosaTicked_SaysWhatSheChangedSinceTheLastRead()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await Read(t);
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        var (text, _) = await Read(t);

        Assert.Contains("Since you last read it (version 1):\n- version 2, by Rosa: replace /steps/1/done: true\n", text);
    }

    [Fact]
    public async Task Read_AfterATickThatTestedTheStepFirst_SaysOnlyWhatChanged()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await Read(t);
        (await Patch(t.W.Rosa, new object[] { new { op = "test", path = "/steps/1/text", value = "Tax rounding" }, new { op = "replace", path = "/steps/1/done", value = true } }, ifVersion: 1)).EnsureSuccessStatusCode();

        var (text, _) = await Read(t);

        Assert.Contains("- version 2, by Rosa: replace /steps/1/done: true\n", text);
    }

    [Fact]
    public async Task Read_TwiceWithNothingBetween_SaysNothingChanged()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await Read(t);

        var (text, _) = await Read(t);

        Assert.Contains("Nothing changed since you last read it (version 1).", text);
    }

    [Fact]
    public async Task Read_MarksThePlanAsTheCanvassContent()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, _) = await Read(t);

        Assert.Contains("<canvas-content canvas=\"1\" kind=\"plan\" version=\"1\">\ntitle: Q1 launch\ninput: {\"name\":\"Q1 launch\"}\nstate: {\"steps\":[{\"text\":\"Compare three tax APIs\"", text);
        Assert.EndsWith("</canvas-content>\n" + CanvasTools.ContentNote, text);
    }

    [Fact]
    public async Task Read_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, _) = await Read(t);

        Assert.EndsWith(Mcp.MentionHow, text);
    }

    [Fact]
    public async Task Read_RecordsOnlyTheToolCall()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var before = t.W.App.Events("CanvasOpened", "CanvasStateChanged", "CanvasClosed").Count;

        await Read(t);

        Assert.Equal((before, 1), (t.W.App.Events("CanvasOpened", "CanvasStateChanged", "CanvasClosed").Count,
            t.W.App.Events("CoworkToolCalled").Count(e => e.Str("tool") == "cowork_canvas_read")));
    }

    [Fact]
    public async Task Read_ACanvasThatIsntThere_IsRefused()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, error) = await Read(t, canvas: 9);

        Assert.Equal((true, "There's no canvas 9 in a channel researcher takes part in."), (error, text));
    }

    [Fact]
    public async Task Read_AnArtifact_SaysWhatItIs()
    {
        var (t, _) = await ArtifactWorld.APageShownInRosasThread();
        await using var __ = t;

        var (text, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_canvas_read", new { canvasId = 1, kind = "artifact" });

        Assert.StartsWith("<canvas-content canvas=\"1\" kind=\"artifact\" version=\"1\">\n\"Tax APIs compared\", a page (reports/tax-apis/index.html), version 1.\n</canvas-content>", text);
    }

    [Fact]
    public async Task Read_WhenATickCommitsWhileItIsRead_ListsTheChangesUpToTheVersionItShows()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        await Read(t);
        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();
        await t.W.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        using var c = AConnectionOnWhichSamTicksBeforeTheVersionsAreRead(t, step: 2, ifVersion: 2);

        var (text, _, _) = t.W.App.Services.GetRequiredService<CanvasTools>().Read(c, new Mcp.Caller(t.W.ResearcherId, t.Thread, "researcher"), new JsonObject { ["canvasId"] = Q1Launch });

        Assert.Contains("Since you last read it (version 1):\n- version 2, by Rosa: replace /steps/1/done: true\n<canvas-content canvas=\"1\" kind=\"plan\" version=\"2\">", text);
    }
}
