using Dapper;

namespace CoWork.Server.Tests.Automations;

/// <summary>A Post step's text names the trigger post, the post the run's thread hangs off, wherever the step posts: {post.channel} is where it
/// was posted, {post.author} who wrote it, {post.link} says whose post in which channel.</summary>
public class PostStepTests
{
    /// <summary>Rosa's "Tell general": whenever anyone posts in #checkout-app, post <paramref name="text"/> in #general as the automation.</summary>
    static async Task<long> RosaTurnsOnTellGeneral(AutomationsWorld w, string text) => await w.RosaTurnsOnTriage(new
    {
        name = "Tell general",
        trigger = new { kind = "post", channelId = w.CheckoutAppChannel, author = new { kind = "anyone" }, notAReply = true },
        steps = new[] { new { kind = "post", channelId = w.General, text } },
        whoAnswers = new { kind = "person", personId = w.Rosa.Id },
    });

    /// <summary>Sam posts in #checkout-app; waits for the run and returns what Tell general posted in #general.</summary>
    static async Task<string> WhatTellGeneralPostsAfterSamPosts(AutomationsWorld w, long tellGeneral)
    {
        await w.Sam.Post(w.CheckoutAppChannel, "The refund flow is ready for a look.");
        await w.RunsOf(tellGeneral);
        return w.App.Sql().QuerySingle<string>("SELECT body FROM posts WHERE channel_id=@g AND author_id=@tellGeneral", new { g = w.General, tellGeneral });
    }

    [Fact]
    public async Task PostChannel_NamesTheTriggerPostsChannel_NotTheStepsOwn()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var tellGeneral = await RosaTurnsOnTellGeneral(w, "Something new in {post.channel}.");

        var body = await WhatTellGeneralPostsAfterSamPosts(w, tellGeneral);

        Assert.Equal("Something new in #checkout-app.", body);
    }

    [Fact]
    public async Task PostAuthor_NamesWhoWroteTheTriggerPost_NotTheAutomation()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var tellGeneral = await RosaTurnsOnTellGeneral(w, "{post.author} posted.");

        var body = await WhatTellGeneralPostsAfterSamPosts(w, tellGeneral);

        Assert.Equal("Sam posted.", body);
    }

    [Fact]
    public async Task PostLink_InAPost_SaysWhosePostInWhichChannel()
    {
        await using var w = await AutomationsWorld.CheckoutApp();
        var tellGeneral = await RosaTurnsOnTellGeneral(w, "See {post.link}.");

        var body = await WhatTellGeneralPostsAfterSamPosts(w, tellGeneral);

        Assert.Equal("See Sam's post in #checkout-app.", body);
    }
}
