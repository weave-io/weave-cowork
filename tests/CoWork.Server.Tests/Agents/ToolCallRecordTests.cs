using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>Every call an agent makes to CoWork's tools is on the record (CoworkToolCalled), the refused ones too, for whoever started the thread.</summary>
public class ToolCallRecordTests
{
    static List<(string Tool, bool Refused, long Behalf)> Calls(ResearcherThread t) =>
        t.W.App.Sql().Query<(string Tool, bool Refused, long Behalf)>(
            "SELECT json_extract(data,'$.tool'), json_extract(data,'$.refused'), on_behalf_of FROM events WHERE type='CoworkToolCalled' ORDER BY position").ToList();

    [Fact]
    public async Task ToolCall_IsRecordedOncePerCall()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { });
        await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.Equal(new[] { "cowork_read_channel", "cowork_search" }, Calls(t).Select(x => x.Tool));
    }

    [Fact]
    public async Task ToolCall_ToTheDesignGuide_IsRecorded()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await McpCall.Tool(t.W.App, t.Token, "cowork_design_guide", new { });

        Assert.Equal("cowork_design_guide", Assert.Single(Calls(t)).Tool);
    }

    [Fact]
    public async Task ToolCall_Refused_IsRecordedAsRefused()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { });
        await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { channel = "#leads" });

        Assert.Equal(new[] { false, true }, Calls(t).Select(x => x.Refused));
    }

    [Fact]
    public async Task ToolCall_IsRecordedForWhoStartedTheThread()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.Equal(t.W.Rosa.Id, Assert.Single(Calls(t)).Behalf);
    }
}
