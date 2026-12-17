using System.Text.Json.Nodes;

namespace CoWork.Server.Tests.Agents;

/// <summary>What CoWork's MCP server tells a harness before any tool is called: who it is, its tools, and instructions that give each call's
/// shape and its rules (what a harness shows before any tool's description).</summary>
public class McpHandshakeTests
{
    static Task<ResearcherThread> AResearcherThread() => ResearcherThread.StartedBy(w => w.Rosa, "@researcher what does finance want?");

    static async Task<JsonNode> Initialize(ResearcherThread t) =>
        (await McpCall.Send(t.W.App, t.Token, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "t", version = "0" } })).Body!["result"]!;

    [Fact]
    public async Task Initialize_SaysItIsCoworkWithTools()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Equal(("cowork", true), ((string)init["serverInfo"]!["name"]!, init["capabilities"]!["tools"] is not null));
    }

    [Fact]
    public async Task Initialize_InstructionsGiveCoworkShowsShape()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Contains("cowork_show({ path, title?, open? })", (string)init["instructions"]!);
    }

    [Fact]
    public async Task Initialize_InstructionsSayCoworkShowTakesThePathOfAFileInTheWorkspace()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Contains("cowork_show takes the path of a file, never its content: write the file inside your workspace (your working directory) first", (string)init["instructions"]!);
    }

    /// <summary>Any agent is sent to the design guide before it writes a page, as a skill or through the tool.</summary>
    [Fact]
    public async Task Initialize_InstructionsSendTheAgentToTheDesignGuide()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Contains("the cowork-design skill if you have it, otherwise cowork_design_guide({})", (string)init["instructions"]!);
    }

    /// <summary>Live check, 13 December 2026: OpenCode went straight to cowork_canvas_open from these instructions and guessed a plan's steps
    /// wrong once; cowork_canvas_kinds has their shape, so the instructions send it there first.</summary>
    [Fact]
    public async Task Initialize_InstructionsSendTheAgentToTheCanvasKindsFirst()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Contains("first call cowork_canvas_kinds({}), which says which kinds you may open here and the input and state each takes", (string)init["instructions"]!);
    }

    [Fact]
    public async Task Initialize_InstructionsSayAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await AResearcherThread();

        var init = await Initialize(t);

        Assert.Contains("an @handle in it mentions that member, and an agent you mention is given work", (string)init["instructions"]!);
    }

    [Fact]
    public async Task ToolsList_NamesCoworksTools()
    {
        await using var t = await AResearcherThread();

        var tools = (await McpCall.Send(t.W.App, t.Token, "tools/list")).Body!["result"]!["tools"]!.AsArray().Select(x => (string)x!["name"]!).ToArray();

        Assert.Equal(new[] { "cowork_read_channel", "cowork_search", "cowork_resolve_thread", "cowork_catalogue_search", "cowork_filing_queue", "cowork_file_card", "cowork_confirm_card", "cowork_skip_source", "cowork_topics", "cowork_topic_facts", "cowork_show", "cowork_design_guide", "cowork_remind", "cowork_draft_automation", "cowork_tag_post",
            "cowork_canvas_kinds", "cowork_canvas_open", "cowork_canvas_read", "cowork_canvas_write", "cowork_canvas_act", "cowork_doc_read", "cowork_doc_edit", "cowork_doc_suggest", "cowork_board_read", "cowork_board_draw", "cowork_find_resources", "cowork_request_access", "cowork_remember", "cowork_recall", "cowork_forget" }, tools);
    }
}
