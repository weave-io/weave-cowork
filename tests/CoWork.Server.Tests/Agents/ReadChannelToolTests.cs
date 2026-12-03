namespace CoWork.Server.Tests.Agents;

/// <summary>cowork_read_channel: an agent pulls what's said in its channel or a thread when it needs it (rule 3), inside its boundary.</summary>
public class ReadChannelToolTests
{
    [Fact]
    public async Task ReadChannel_WithNoChannel_ReadsTheThreadsChannel()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, error) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { });

        Assert.False(error);
        Assert.StartsWith("#checkout-app (Checkout app), the last", read);
        Assert.Contains("Sam: Finance wants partial refunds by January.", read);
    }

    [Fact]
    public async Task ReadChannel_OfAChannelTheAgentIsNotIn_IsRefusedAsOutsideItsBoundary()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var refused = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { channel = "#leads" });

        Assert.Equal(("researcher can't read #leads: it isn't a channel researcher takes part in, so it's outside its boundary.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfAThread_ReadsItsPosts()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains("Rosa: @researcher what does finance want?", read);
    }
}
