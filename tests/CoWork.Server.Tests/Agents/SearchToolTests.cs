namespace CoWork.Server.Tests.Agents;

/// <summary>cowork_search: an agent searches what it may see, never a channel outside its boundary, and finds outcomes first.</summary>
public class SearchToolTests
{
    [Fact]
    public async Task Search_FindsWhatTheAgentMaySee()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.Contains("partial refunds by January", found);
    }

    [Fact]
    public async Task Search_NeverFindsAPrivateChannelTheAgentIsNotIn()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "refunds" });

        Assert.DoesNotContain("40k", found);
    }

    [Fact]
    public async Task Search_ForWhatOnlyAChannelOutsideItsBoundarySays_FindsNothing()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (nothing, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "Q4 budget" });

        Assert.Equal("Nothing found for \"Q4 budget\" in what researcher may see.", nothing);
    }

    [Fact]
    public async Task Search_AfterAThreadIsResolved_FindsItsOutcomeFirst()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        await t.Resolve();

        var (found, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_search", new { query = "finance" });

        Assert.StartsWith("Outcomes:\n- What finance wants (thread", found);
    }
}
