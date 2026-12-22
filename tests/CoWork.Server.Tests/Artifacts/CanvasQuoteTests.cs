using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A reply written in the ask box under a canvas quotes the canvas and the version its author was looking at: the agent hears which
/// canvas, of which kind, and how to read and change it. A quote of a canvas from another thread is refused.</summary>
public class CanvasQuoteTests
{
    static async Task<ResearcherThread> APlanOpenedAndTheTurnEnded()
    {
        var t = await AQ1LaunchPlanInRosasThread();
        await t.Box.End();
        await Wait.Until(() => t.W.App.Events("TurnEnded").Count == 1, "the turn");
        return t;
    }

    static Task<HttpResponseMessage> RosaQuotesThePlan(ResearcherThread t, string body, long thread, int version = 1) =>
        t.W.Rosa.Http.PostAsJsonAsync($"/api/channels/{t.W.Channel}/posts", new { body, threadId = thread, quote = new { canvasId = Q1Launch, version } });

    [Fact]
    public async Task Reply_QuotingThePlan_ShowsWhatItsAboutOnThePost()
    {
        await using var t = await APlanOpenedAndTheTurnEnded();

        var reply = await RosaQuotesThePlan(t, "@researcher add a step for the refunds", t.Thread);

        var quote = (await reply.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("meta").GetProperty("quote");
        Assert.Equal((1L, "plan", "Q1 launch", 1), (quote.GetProperty("canvasId").GetInt64(), quote.GetProperty("kind").GetString(), quote.GetProperty("title").GetString(), quote.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Reply_QuotingThePlan_TellsTheAgentWhichCanvasAndHowToReadIt()
    {
        await using var t = await APlanOpenedAndTheTurnEnded();

        (await RosaQuotesThePlan(t, "@researcher add a step for the refunds", t.Thread)).EnsureSuccessStatusCode();

        Assert.Contains("canvas=\"1\" kind=\"plan\" title=\"Q1 launch\" version=\"1\" about=\"a reply about the plan beside the thread, as it was at version 1; " +
            "read it with cowork_canvas_read and change it with cowork_canvas_write\">@researcher add a step for the refunds</cowork-message>", (await t.Box.NextDelivery()).Text);
    }

    [Fact]
    public async Task Reply_QuotingAVersionThePlanHasntReached_IsRefused()
    {
        await using var t = await APlanOpenedAndTheTurnEnded();

        Assert.Equal(HttpStatusCode.BadRequest, (await RosaQuotesThePlan(t, "this?", t.Thread, version: 4)).StatusCode);
    }

    [Fact]
    public async Task Reply_QuotingThePlanFromAnotherThread_IsRefused()
    {
        await using var t = await APlanOpenedAndTheTurnEnded();
        var elsewhere = (await t.W.Sam.Post(t.W.Channel, "Unrelated: the cart button is misaligned")).GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.BadRequest, (await RosaQuotesThePlan(t, "this?", elsewhere)).StatusCode);
    }
}
