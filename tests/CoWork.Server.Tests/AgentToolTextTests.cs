using System.Text;
using CoWork.Contracts;

namespace CoWork.Server.Tests;

/// <summary>What CoWork's tools tell an agent ends every line in "\n", whichever OS the server runs on. On Windows, StringBuilder.AppendLine
/// ended them in "\r\n"; the server and the contracts don't build with AppendLine or Environment.NewLine (src/BannedSymbols.txt).</summary>
public class AgentToolTextTests
{
    [Fact]
    public void Line_AppendsTheTextAndALineFeed()
    {
        var sb = new StringBuilder();

        sb.Line("Outcomes:").Line("- What finance wants").Line();

        Assert.Equal("Outcomes:\n- What finance wants\n\n", sb.ToString());
    }

    [Fact]
    public async Task Reading_a_channel_a_thread_and_searching_answer_in_lines_that_end_in_a_line_feed_only()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Sam.Post(w.Channel, "Finance wants partial refunds by January.");
        await w.Sam.Post(w.Channel, "Our tax step rounds refunds per line.");
        var thread = (await w.Rosa.Post(w.Channel, "@researcher what does finance want about refunds?")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        await w.Pool.Report(create.Spec.SandboxId, SandboxStates.Running);
        await using var box = await FakeSandbox.Connect(w.App, create.Spec);
        await box.NextDelivery();
        var token = create.Spec.ThreadToken;

        var (channel, _) = await McpCall.Tool(w.App, token, "cowork_read_channel", new { });
        var (root, _) = await McpCall.Tool(w.App, token, "cowork_read_channel", new { threadId = thread });
        var (found, _) = await McpCall.Tool(w.App, token, "cowork_search", new { query = "refunds" });

        Assert.Equal((false, false, false), (channel.Contains('\r'), root.Contains('\r'), found.Contains('\r')));
    }
}
