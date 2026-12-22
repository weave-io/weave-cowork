namespace CoWork.Server.Tests.Agents;

/// <summary>A mention of an agent starts a thread on the post and reaches the agent's harness session wrapped with its author (rule 4); a reply
/// in that thread that mentions it goes to the same harness session.</summary>
public class MentionDeliveryTests
{
    [Fact]
    public async Task Mention_OfAnAgent_StartsAThreadOnThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var post = await w.Alex.Post(w.Channel, "@reviewer what does this repository do?");

        Assert.True(post.GetProperty("hasThread").GetBoolean());
    }

    [Fact]
    public async Task Mention_OfAnAgent_IsDeliveredForTheThreadOnThePost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var thread = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();

        Assert.Equal(thread, (await w.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Mention_OfAnAgent_IsDeliveredWrappedWithItsAuthor()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var thread = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();

        Assert.Equal($"<cowork-message from=\"@alex\" name=\"Alex\" owner=\"true\" channel=\"#checkout-app\" thread=\"{thread}\">@reviewer what does this repository do?</cowork-message>",
            (await w.Reviewer.NextDelivery()).Text);
    }

    [Fact]
    public async Task Mention_OfAnAgent_GivesTheRunnerItsInstructionsAndHarnessCommand()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        await w.Alex.Post(w.Channel, "@reviewer what does this repository do?");

        var d = await w.Reviewer.NextDelivery();
        Assert.Equal("Be brief.", d.Instructions);
        Assert.Equal(new[] { "opencode", "acp" }, d.HarnessCommand);
    }

    /// <summary>Alex starts a thread with reviewer and its turn ends.</summary>
    static async Task<long> AThreadWithTheReviewer(PersonalAgentWorld w)
    {
        var thread = (await w.Alex.Post(w.Channel, "@reviewer hello")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery(); await w.Reviewer.End(thread);
        return thread;
    }

    [Fact]
    public async Task Reply_ThatMentionsTheAgent_IsDeliveredForTheSameThread()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadWithTheReviewer(w);

        await w.Rosa.Post(w.Channel, "@reviewer and what tests does it have?", thread);

        Assert.Equal(thread, (await w.Reviewer.NextDelivery()).ThreadId);
    }

    [Fact]
    public async Task Reply_BySomeoneOtherThanTheOwner_IsDeliveredSayingWhoWroteIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var thread = await AThreadWithTheReviewer(w);

        await w.Rosa.Post(w.Channel, "@reviewer and what tests does it have?", thread);

        var text = (await w.Reviewer.NextDelivery()).Text;
        Assert.Contains("from=\"@rosa\"", text);
        Assert.Contains("owner=\"false\"", text);
    }
}
