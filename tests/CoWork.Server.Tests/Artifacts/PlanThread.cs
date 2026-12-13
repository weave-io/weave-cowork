using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>What the canvas tests share: Rosa's thread with researcher, in which researcher opens the plan "Q1 launch" (canvas 1) with three
/// steps, the second Rosa's ("Tax rounding"); and how people tick a step and agents read the plan.</summary>
static class PlanThread
{
    public const long Q1Launch = 1;

    public static readonly object ThreeSteps = new
    {
        steps = new object[]
        {
            new { text = "Compare three tax APIs", owner = "researcher", done = true },
            new { text = "Tax rounding", owner = "rosa", done = false },
            new { text = "Tell support what changes", owner = "sam", done = false },
        },
    };

    public static Task<(string Text, bool Error)> OpenQ1Launch(ResearcherThread t, object? state = null) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_canvas_open", new { kind = "plan", input = new { name = "Q1 launch" }, state = state ?? ThreeSteps });

    /// <summary>Rosa asks researcher to keep a plan; it opens "Q1 launch" (canvas 1, version 1) beside her thread.</summary>
    public static async Task<ResearcherThread> AQ1LaunchPlanInRosasThread()
    {
        var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher keep a plan for the Q1 launch");
        var (text, error) = await OpenQ1Launch(t);
        Assert.False(error, text);
        return t;
    }

    public static Task<HttpResponseMessage> Tick(Person who, int step, int ifVersion, long canvas = Q1Launch) =>
        Patch(who, new[] { new { op = "replace", path = $"/steps/{step}/done", value = true } }, ifVersion, canvas);

    public static Task<HttpResponseMessage> Patch(Person who, object patch, int ifVersion, long canvas = Q1Launch) =>
        who.Http.PatchAsJsonAsync($"/api/canvases/{canvas}/state", new { patch, ifVersion });

    public static Task<(string Text, bool Error)> Read(ResearcherThread t, long canvas = Q1Launch) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_canvas_read", new { canvasId = canvas });

    public static async Task<JsonElement> Canvas(Person who, long canvas = Q1Launch, int? version = null) =>
        await who.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}{(version is null ? "" : $"?version={version}")}");

    public static bool Done(JsonElement canvas, int step) => canvas.GetProperty("state").GetProperty("steps")[step].GetProperty("done").GetBoolean();
}
