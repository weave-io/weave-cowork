using System.Text.Json.Nodes;
using CoWork.Contracts;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A harness's tool calls become tool rows: a start, updates and an end, each titled by what the tool touched.</summary>
public class ToolRowTests
{
    static JsonNode Update(string json) => JsonNode.Parse(json)!;
    static StreamEvent TheOnlyEventFor(string json, string? workspace = null) => AcpAdapter.Map(1, Update(json), workspace).Single();

    /// <summary>Where the OpenCode 2.4.1 updates below were recorded.</summary>
    const string CheckoutApp = "/home/alex/checkout-app";

    [Fact]
    public void Map_AToolCall_StartsARunningToolRow()
    {
        var start = TheOnlyEventFor("""{"sessionUpdate":"tool_call","toolCallId":"c1","title":"Read a.txt","kind":"read","status":"in_progress"}""");

        Assert.Equal((StreamKinds.ToolStart, "c1", "Read a.txt", "read", "running"), (start.Kind, start.ToolId, start.Title, start.ToolKind, start.Status));
    }

    [Fact]
    public void Map_ACompletedToolUpdate_EndsTheToolRow()
    {
        var end = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"c1","status":"completed"}""");

        Assert.Equal((StreamKinds.ToolEnd, "c1", "completed"), (end.Kind, end.ToolId, end.Status));
    }

    [Fact]
    public void Map_ClaudeCodesCompletedUpdate_WhoseRawOutputIsText_EndsTheToolRow()
    {
        // @agentclientprotocol/claude-agent-acp 0.117.1, a Read finishing (14 Dec 2026): no title, and rawOutput is the file's text, not an object
        var end = TheOnlyEventFor("""{"_meta":{"claudeCode":{"toolName":"Read"}},"toolCallId":"toolu_01ABC","sessionUpdate":"tool_call_update","status":"completed","rawOutput":"1\texport function refundLine() {}\n2\t","content":[{"type":"content","content":{"type":"text","text":"```\n1\texport function refundLine() {}\n```"}}]}""");

        Assert.Equal((StreamKinds.ToolEnd, "toolu_01ABC", "completed"), (end.Kind, end.ToolId, end.Status));
    }

    [Fact]
    public void Map_AnInProgressUpdateWithNothingNew_SendsNothing()
    {
        var events = AcpAdapter.Map(1, Update("""{"sessionUpdate":"tool_call_update","toolCallId":"c1","status":"in_progress"}"""));

        Assert.Empty(events);
    }

    [Fact]
    public void Map_AToolCallWithALocation_IsTitledByThePathItTouched()
    {
        var e = AcpAdapter.Map(1, Update("""{"sessionUpdate":"tool_call","toolCallId":"c","title":"read","kind":"read","locations":[{"path":"src/Api.cs"}]}""")).First();

        Assert.Equal("src/Api.cs", e.Title);          // the row already says "read"
    }

    [Fact]
    public void Map_ASearchToolCall_IsTitledByTheToolAndItsPattern()
    {
        var e = AcpAdapter.Map(1, Update("""{"sessionUpdate":"tool_call","toolCallId":"c","title":"glob","kind":"search","rawInput":{"pattern":"**/*.csproj"}}""")).First();

        Assert.Equal("glob **/*.csproj", e.Title);
    }

    [Fact]
    public void Map_AToolCallWithNoLocations_IsStillDescribedByItsInput()
    {
        var e = AcpAdapter.Map(1, Update("""{"sessionUpdate":"tool_call","toolCallId":"c","title":"bash","locations":[],"rawInput":{"command":"ls"}}""")).First();

        Assert.Equal("bash ls", e.Title);
    }

    // Real OpenCode 2.4.1 output (docs/build/oc2-tool-calls.jsonl): the first tool_call is bare, the detail comes in the in_progress update

    [Fact]
    public void Map_ABareOpenCodeToolCall_IsTitledByTheToolAlone()
    {
        var start = TheOnlyEventFor("""{"sessionUpdate":"tool_call","toolCallId":"a","name":"grep","title":"grep","kind":"search","status":"pending","locations":[],"rawInput":{}}""", CheckoutApp);

        Assert.Equal("grep", start.Title);
    }

    [Fact]
    public void Map_TheInProgressUpdateAfterABareToolCall_UpdatesTheRowWithTheDetail()
    {
        var up = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"a","status":"in_progress","kind":"search","title":"grep","locations":[],"rawInput":{"pattern":"roundTax","caseSensitive":false}}""", CheckoutApp);

        Assert.Equal((StreamKinds.ToolUpdate, "a", "grep roundTax", null), (up.Kind, up.ToolId, up.Title, up.Status));
    }

    [Fact]
    public void Map_AReadInsideTheWorkspace_IsTitledByThePathRelativeToTheWorkspace()
    {
        var up = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"b","status":"in_progress","kind":"read","title":"read","locations":[{"path":"/home/alex/checkout-app/src/Api.cs"}],"rawInput":{"path":"/home/alex/checkout-app/src/Api.cs","limit":2000}}""", CheckoutApp);

        Assert.Equal("src/Api.cs", up.Title);
    }

    [Fact]
    public void Map_AReadOfTheWorkspaceItself_IsTitledDot()
    {
        var up = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"e","status":"in_progress","kind":"read","title":"read","rawInput":{"path":"/home/alex/checkout-app"}}""", CheckoutApp);

        Assert.Equal(".", up.Title);
    }

    [Fact]
    public void Map_ASearchWithAPath_IsTitledByWhatItLookedForNotWhereItLooked()
    {
        // a search's "path" is where it looked, not what it looked for
        var up = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"d","status":"in_progress","kind":"search","title":"grep","rawInput":{"pattern":"roundTax","path":"/home/alex/checkout-app/src"}}""", CheckoutApp);

        Assert.Equal("grep roundTax", up.Title);
    }

    [Fact]
    public void Map_AShellToolWhoseOnlyLocationIsItsWorkingFolder_IsTitledByTheCommand()
    {
        // a shell tool's only location is its working folder: the command is the detail
        var sh = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"c","status":"in_progress","kind":"execute","title":"ls src","locations":[{"path":"/home/alex/checkout-app"}],"rawInput":{"command":"ls src","cwd":"/home/alex/checkout-app"}}""", CheckoutApp);

        Assert.Equal("ls src", sh.Title);
    }

    [Fact]
    public void Map_ACompletedUpdateWithNoTitleOrInput_EndsTheRowWithoutBlankingItsTitle()
    {
        // the completed update carries neither title nor input: it must not blank the row
        var end = TheOnlyEventFor("""{"sessionUpdate":"tool_call_update","toolCallId":"b","status":"completed","locations":[{"path":"/home/alex/checkout-app/src/Api.cs"}]}""", CheckoutApp);

        Assert.Equal((StreamKinds.ToolEnd, null), (end.Kind, end.Title));
    }
}
