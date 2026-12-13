using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A canvas's card in its thread: Conversation's thread view builds it from CanvasOpened (with the post id Open canvas gave it) and
/// keeps its version in step, so everyone in the thread can open the canvas; agents reading the thread are told which canvas it is.</summary>
public class CanvasCardTests
{
    static (long Author, string Body, JsonElement Meta) Card(ResearcherThread t)
    {
        var row = t.W.App.Sql().QueryFirst<(long Author, string Body, string Meta)>("SELECT author_id, body, meta FROM posts WHERE kind='canvas'");
        return (row.Author, row.Body, JsonDocument.Parse(row.Meta).RootElement);
    }

    [Fact]
    public async Task Open_APlan_PutsItsCardInTheThreadByTheAgent()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var card = Card(t);

        Assert.Equal((t.W.ResearcherId, "Q1 launch", 1L, "plan", 1), (card.Author, card.Body, card.Meta.GetProperty("canvasId").GetInt64(), card.Meta.GetProperty("kind").GetString(), card.Meta.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Tick_ShowsTheNewVersionOnTheCard()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        (await Tick(t.W.Rosa, step: 1, ifVersion: 1)).EnsureSuccessStatusCode();

        Assert.Equal((2, t.W.Rosa.Id), (Card(t).Meta.GetProperty("version").GetInt32(), Card(t).Meta.GetProperty("by").GetInt64()));
    }

    [Fact]
    public async Task Close_SaysSoOnTheCard()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        (await t.W.Sam.Http.DeleteAsync("/api/canvases/1")).EnsureSuccessStatusCode();

        Assert.Equal("closed", Card(t).Meta.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Canvas_SaysWhichPostIsItsCard()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var cardId = t.W.App.Sql().ExecuteScalar<long>("SELECT id FROM posts WHERE kind='canvas'");

        Assert.Equal(cardId, (await Canvas(t.W.Sam)).GetProperty("postId").GetInt64());
    }

    [Fact]
    public async Task ReadChannel_TheThread_NamesTheCanvasOnItsCard()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();

        var (text, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains("(opened plan “Q1 launch”, canvas 1, now at version 1; read it with cowork_canvas_read)", text);
    }
}
