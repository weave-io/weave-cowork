using System.Text;
using System.Text.Json.Nodes;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A finished tool reports how much it printed and a hash, always; the text itself only when the agent records full tool output.</summary>
public class ToolOutputTests
{
    static JsonNode AFinishedToolThatPrinted(string output) =>
        JsonNode.Parse($$$"""{"sessionUpdate":"tool_call_update","toolCallId":"a","status":"completed","rawOutput":{"output":"{{{output}}}"}}""")!;

    [Fact]
    public void Map_AFinishedTool_ReportsHowMuchItPrintedAndItsHashButNotTheText()
    {
        var end = AcpAdapter.Map(1, AFinishedToolThatPrinted("hello")).Single();

        Assert.Equal((5L, "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824", null), (end.OutputBytes, end.OutputSha256, end.Output));
    }

    [Fact]
    public void Map_AFinishedToolOfAnAgentThatRecordsOutput_CarriesTheText()
    {
        var end = AcpAdapter.Map(1, AFinishedToolThatPrinted("hello"), null, true).Single();

        Assert.Equal("hello", end.Output);
    }

    [Fact]
    public void Map_AFinishedToolWithContentBlocks_JoinsTheirTextLineByLine()
    {
        // content as ACP sends it: a list of text blocks
        var update = JsonNode.Parse("""{"sessionUpdate":"tool_call_update","toolCallId":"a","status":"completed","content":[{"type":"content","content":{"type":"text","text":"a"}},{"type":"content","content":{"type":"text","text":"b"}}]}""")!;

        var end = AcpAdapter.Map(1, update, null, true).Single();

        Assert.Equal("a\nb", end.Output);
    }

    [Fact]
    public void Map_AFinishedToolThatPrintedNothing_ReportsNoSize()
    {
        var end = AcpAdapter.Map(1, JsonNode.Parse("""{"sessionUpdate":"tool_call_update","toolCallId":"a","status":"completed"}""")!).Single();

        Assert.Null(end.OutputBytes);
    }

    [Fact]
    public void Cap_OutputOver64KB_IsCutTo64KB()
    {
        var capped = AcpAdapter.Cap(new string('x', 70_000));

        Assert.Equal(64 * 1024, Encoding.UTF8.GetByteCount(capped!));
    }
}
