using System.Text.Json.Nodes;
using CoWork.Contracts;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A CoWork tool called through OpenCode's code tool gets a row named by the tool and its arguments, not "execute".</summary>
public class McpToolRowTests
{
    /// <summary>What OpenCode 2.4.1 sends for an MCP call (checked 25 Nov 2026): a bare "execute", then the code that calls it.</summary>
    static JsonObject AnExecuteUpdateRunning(string code) => new()
    {
        ["sessionUpdate"] = "tool_call_update", ["toolCallId"] = "t1", ["status"] = "in_progress", ["kind"] = "other", ["title"] = "execute",
        ["locations"] = new JsonArray(), ["rawInput"] = new JsonObject { ["code"] = code },
    };

    /// <summary>An update as it arrives: parsed from the line OpenCode wrote.</summary>
    static JsonNode ASearchAsOpenCodeWroteIt() => JsonNode.Parse("{\"sessionUpdate\":\"tool_call_update\",\"toolCallId\":\"t2\",\"status\":\"in_progress\",\"kind\":\"other\",\"title\":\"execute\",\"locations\":[],\"rawInput\":{\"code\":\"\\nconst result = await tools.cowork.cowork_search({ query: 'Q4 refund budget' });\\nreturn result;\\n\"}}")!;

    /// <summary>Recorded from a sandbox on 25 Nov 2026: a bare "execute", three in_progress updates with the model's code (here
    /// tools["cowork"].cowork_read_channel(…), which the first parser didn't match), and the completed update with OpenCode's own record.</summary>
    static string[] TheRecordedUpdates() => File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "oc2-mcp-tool-calls.jsonl"));

    /// <summary>The recording with code the parser can't read at all: the model destructured the tools.</summary>
    static string[] TheRecordedUpdatesWithDestructuredCode()
    {
        var lines = TheRecordedUpdates();
        var odd = lines.Select(l =>
        {
            var n = JsonNode.Parse(l)!;
            if (n["rawInput"]?["code"] is JsonValue c)
                n["rawInput"]!["code"] = c.GetValue<string>().Replace("tools[\"cowork\"].", "(({ cowork }) => cowork)(tools).");
            return n.ToJsonString();
        }).ToArray();
        if (lines.SequenceEqual(odd)) throw new InvalidOperationException("The recording no longer has tools[\"cowork\"] code to destructure.");
        return odd;
    }

    /// <summary>Replays OpenCode 2.4.1's tool updates through the adapter and keeps each row's title as the server does: a later non-empty
    /// title (a toolUpdate, then the toolEnd) replaces the one before.</summary>
    static List<(string Title, string? Status)> RowsAsTheServerKeepsThem(IEnumerable<string> lines)
    {
        var rows = new Dictionary<string, (string Title, string? Status)>();
        foreach (var line in lines)
            foreach (var e in AcpAdapter.Map(42, JsonNode.Parse(line)!, "/work/repo"))
                rows[e.ToolId!] = e.Kind switch
                {
                    StreamKinds.ToolStart => (e.Title!, e.Status),
                    _ => (string.IsNullOrEmpty(e.Title) ? rows[e.ToolId!].Title : e.Title!, e.Kind == StreamKinds.ToolEnd ? e.Status : rows[e.ToolId!].Status),
                };
        return rows.Values.ToList();
    }

    [Fact]
    public void Describe_ACoworkToolCalledThroughOpenCodesCodeTool_IsTheToolAndItsArgument()
    {
        var update = AnExecuteUpdateRunning("\nconst result = await tools.cowork.cowork_read_channel({ channel: '#checkout-app' });\nreturn result;\n");

        Assert.Equal("cowork_read_channel #checkout-app", AcpAdapter.Describe(update));
    }

    [Fact]
    public void Describe_TheUpdateAsOpenCodeWroteIt_IsTheToolAndItsArgument()
    {
        Assert.Equal("cowork_search Q4 refund budget", AcpAdapter.Describe(ASearchAsOpenCodeWroteIt()));
    }

    [Fact]
    public void Describe_AnArgumentWithBrackets_KeepsItWhole()
    {
        var update = AnExecuteUpdateRunning("await tools.cowork.cowork_resolve_thread({ title: \"Rounding (per line) fixed\", summary: \"See (1) and (2).\" })");

        Assert.Equal("cowork_resolve_thread Rounding (per line) fixed", AcpAdapter.Describe(update));
    }

    [Fact]
    public void Describe_TwoToolCallsInOneCode_NamesBoth()
    {
        var update = AnExecuteUpdateRunning("await tools.cowork.cowork_search({ query: \"refund rounding\" }); await tools.cowork.cowork_resolve_thread({ summary: 'done' })");

        Assert.Equal("cowork_search refund rounding, cowork_resolve_thread done", AcpAdapter.Describe(update));
    }

    [Fact]
    public void Map_ARunningCoworkToolCall_IsAToolUpdate()
    {
        var e = AcpAdapter.Map(42, ASearchAsOpenCodeWroteIt()).Single();

        Assert.Equal(StreamKinds.ToolUpdate, e.Kind);
    }

    [Fact]
    public void Map_ARunningCoworkToolCallInAWorkspace_IsTitledByTheToolAndItsArgument()
    {
        var e = AcpAdapter.Map(42, ASearchAsOpenCodeWroteIt(), "/work/repo").Single();

        Assert.Equal("cowork_search Q4 refund budget", e.Title);
    }

    [Fact]
    public void Map_TheRecordedUpdateSequence_NamesEachRowAndEndsItCompleted()
    {
        var rows = RowsAsTheServerKeepsThem(TheRecordedUpdates());

        Assert.Equal(new (string, string?)[] { ("cowork_read_channel #checkout-app", "completed"), ("cowork_resolve_thread Finance partial refunds requirement", "completed") }, rows.Select(r => (r.Title, r.Status)));
    }

    [Fact]
    public void Map_ARunningCallInBracketForm_IsNamedByTheTool()
    {
        // while it runs, the bracket form (tools["cowork"].…) is named too
        var running = AcpAdapter.Map(42, JsonNode.Parse(TheRecordedUpdates()[1])!, "/work/repo").Single();

        Assert.Equal((StreamKinds.ToolUpdate, "cowork_read_channel #checkout-app"), (running.Kind, running.Title));
    }

    [Fact]
    public void Map_ARunningCallWhoseCodeCannotBeRead_IsTitledExecute()
    {
        var running = AcpAdapter.Map(42, JsonNode.Parse(TheRecordedUpdatesWithDestructuredCode()[1])!, "/work/repo").Single();

        Assert.Equal("execute", running.Title);
    }

    [Fact]
    public void Map_ACallWhoseCodeCannotBeRead_IsNamedWhenItFinishes()
    {
        var rows = RowsAsTheServerKeepsThem(TheRecordedUpdatesWithDestructuredCode());

        Assert.Equal(new[] { "cowork_read_channel #checkout-app", "cowork_resolve_thread Finance partial refunds requirement" }, rows.Select(r => r.Title));
    }
}
