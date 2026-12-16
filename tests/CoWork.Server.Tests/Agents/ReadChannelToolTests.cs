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
    public async Task ReadChannel_OfAChannelTheAgentIsNotIn_IsRefusedAsNotAvailableHere()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var refused = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { channel = "#leads" });

        Assert.Equal(("#leads isn't available here: researcher reads only channels everyone who can talk to it or read it in this thread may see.", true), refused);
    }

    [Fact]
    public async Task ReadChannel_OfAThread_ReadsItsPosts()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains("Rosa: @researcher what does finance want?", read);
    }

    /// <summary>Rosa's thread with five replies after her question: "one" to "five".</summary>
    static async Task<(ResearcherThread T, long[] Replies)> AThreadWithFiveReplies()
    {
        var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();
        var replies = new List<long>();
        foreach (var word in new[] { "one", "two", "three", "four", "five" })
            replies.Add((await t.W.Sam.Post(t.W.Channel, $"Reply {word}", t.Thread)).GetProperty("id").GetInt64());
        return (t, replies.ToArray());
    }

    [Fact]
    public async Task ReadChannel_AroundAPostOfAThread_ReadsItAndThePostBeforeAndAfterIt()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, around = new[] { replies[2] } });

        Assert.Equal(new[] { replies[1], replies[2], replies[3] }, PostsRead(read));
    }

    [Fact]
    public async Task ReadChannel_AroundTwoPostsApart_ReadsBothWithTheirNeighboursInTheThreadsOrder()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, around = new[] { replies[4], t.Thread } });

        Assert.Equal(new[] { t.Thread, replies[0], replies[3], replies[4] }, PostsRead(read));
    }

    [Fact]
    public async Task ReadChannel_AroundAPost_SaysEachPostsId()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, around = new[] { replies[2] } });

        Assert.Contains($"(post {replies[2]}) Sam: Reply three", read);
    }

    [Fact]
    public async Task ReadChannel_OfAThread_SaysEachPostsIdToCite()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Equal(new[] { t.Thread }.Concat(replies).ToArray(), PostsRead(read));
    }

    [Fact]
    public async Task ReadChannel_OfAThread_SaysHowToCiteAPost()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains("write [post <id>] with its id", read);
    }

    [Fact]
    public async Task ReadChannel_AfterAPostOfAThread_ReadsOnlyThePostsAfterIt()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, after = replies[2] });

        Assert.Equal(new[] { replies[3], replies[4] }, PostsRead(read));
    }

    [Fact]
    public async Task ReadChannel_AfterTheLastPostOfAThread_SaysNothingIsNew()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var read = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, after = replies[4] });

        Assert.Equal(($"Nothing in thread {t.Thread} after post {replies[4]}.", false), read);
    }

    [Fact]
    public async Task ReadChannel_AroundWithoutAThread_IsRefused()
    {
        var (t, replies) = await AThreadWithFiveReplies();
        await using var _t = t;

        var refused = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { around = new[] { replies[2] } });

        Assert.Equal(("around reads posts of one thread: give threadId with it.", true), refused);
    }

    /// <summary>The posts read, by the "(post 12)" on each line, in the order they were read.</summary>
    internal static long[] PostsRead(string read) =>
        System.Text.RegularExpressions.Regex.Matches(read, @"^\[[^\]]+\] \(post (\d+)\)", System.Text.RegularExpressions.RegexOptions.Multiline).Select(m => long.Parse(m.Groups[1].Value)).ToArray();

    /// <summary>A post is read as written, mentions included, and an agent that quoted one gave the agent it mentions work (16 December 2026):
    /// whatever quotes what members wrote says what a mention in the reply does.</summary>
    [Fact]
    public async Task ReadChannel_OfAChannel_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { });

        Assert.Contains(Mcp.MentionHow, read);
    }

    [Fact]
    public async Task ReadChannel_OfAThread_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains(Mcp.MentionHow, read);
    }

    [Fact]
    public async Task ReadChannel_AroundAPost_SaysAMentionInTheReplyGivesAnAgentWork()
    {
        await using var t = await ResearcherThread.AfterSamsNoteAndAPrivateLeadsChannel();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread, around = new[] { t.Thread } });

        Assert.Contains(Mcp.MentionHow, read);
    }
}
