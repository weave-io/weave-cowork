using System.Text;
using CoWork.Contracts;

namespace CoWork.Server.Tests.Conversation;

/// <summary>What CoWork's tools tell an agent ends every line in "\n", whichever OS the server runs on. On Windows, StringBuilder.AppendLine
/// ended them in "\r\n"; the server and the contracts don't build with AppendLine or Environment.NewLine (src/BannedSymbols.txt).</summary>
public class AgentToolTextTests
{
    /// <summary>The researcher team agent's harness session for Rosa's question in #checkout-app, after Sam's two posts there; with its thread token.</summary>
    static async Task<(TeamAgentWorld W, FakeSandbox Box, long Thread, string Token)> ResearcherAnsweringRosa()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Sam.Post(w.Channel, "Finance wants partial refunds by January.");
        await w.Sam.Post(w.Channel, "Our tax step rounds refunds per line.");
        var (thread, create) = await w.Ask(w.Rosa, "@researcher what does finance want about refunds?");
        var box = await w.Start(create.Spec);
        await box.NextDelivery();
        return (w, box, thread, create.Spec.ThreadToken);
    }

    [Fact]
    public void Line_AppendsTheTextAndALineFeed()
    {
        var sb = new StringBuilder();

        sb.Line("Outcomes:").Line("- What finance wants").Line();

        Assert.Equal("Outcomes:\n- What finance wants\n\n", sb.ToString());
    }

    [Fact]
    public async Task ReadChannel_AnswersInLinesThatEndInALineFeedOnly()
    {
        var (w, box, _, token) = await ResearcherAnsweringRosa();
        await using var _w = w; await using var _box = box;

        var (text, _) = await McpCall.Tool(w.App, token, "cowork_read_channel", new { });

        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public async Task ReadThread_AnswersInLinesThatEndInALineFeedOnly()
    {
        var (w, box, thread, token) = await ResearcherAnsweringRosa();
        await using var _w = w; await using var _box = box;

        var (text, _) = await McpCall.Tool(w.App, token, "cowork_read_channel", new { threadId = thread });

        Assert.DoesNotContain('\r', text);
    }

    [Fact]
    public async Task Search_AnswersInLinesThatEndInALineFeedOnly()
    {
        var (w, box, _, token) = await ResearcherAnsweringRosa();
        await using var _w = w; await using var _box = box;

        var (text, _) = await McpCall.Tool(w.App, token, "cowork_search", new { query = "refunds" });

        Assert.DoesNotContain('\r', text);
    }
}
