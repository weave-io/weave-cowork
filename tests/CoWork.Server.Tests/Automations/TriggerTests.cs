namespace CoWork.Server.Tests.Automations;

/// <summary>A trigger, "a post in a channel of the project": which posts fill an automation's to-do.</summary>
public class TriggerTests
{
    const long Deploys = 3, General = 4, CheckoutAppCi = 20, Rosa = 2;

    static Trigger FailedDeploysByCi() => new("post", Deploys, "service", CheckoutAppCi, "failed", NotAReply: true);
    static Trigger AnythingIn(long channel) => new("post", channel, "anyone", null, null, NotAReply: false);

    [Fact]
    public void Matches_APostByTheServiceThatSaysFailed_InAnyCase() =>
        Assert.True(FailedDeploysByCi().Matches(Deploys, null, "Deploy of checkout-app FAILED at migrate", CheckoutAppCi, "service", causedByARun: false));

    [Fact]
    public void Matches_APostWithoutTheWords_DoesNot() =>
        Assert.False(FailedDeploysByCi().Matches(Deploys, null, "Deployed checkout-app 7b41e0d to staging", CheckoutAppCi, "service", causedByARun: false));

    [Fact]
    public void Matches_APostInAnotherChannel_DoesNot() =>
        Assert.False(AnythingIn(Deploys).Matches(General, null, "failed", Rosa, "person", causedByARun: false));

    [Fact]
    public void Matches_APostBySomeoneElse_DoesNot() =>
        Assert.False(FailedDeploysByCi().Matches(Deploys, null, "the deploy failed again", Rosa, "person", causedByARun: false));

    [Fact]
    public void Matches_AReplyInAThread_DoesNotWhenItMustntBeOne() =>
        Assert.False(FailedDeploysByCi().Matches(Deploys, 41, "Deploy failed", CheckoutAppCi, "service", causedByARun: false));

    [Fact]
    public void Matches_AReplyInAThread_DoesWhenRepliesCount() =>
        Assert.True(AnythingIn(Deploys).Matches(Deploys, 41, "failed again", Rosa, "person", causedByARun: false));

    [Fact]
    public void Matches_APostARunMade_NeverDoes() =>
        Assert.False(AnythingIn(Deploys).Matches(Deploys, null, "failed", Rosa, "person", causedByARun: true));

    [Fact]
    public void Matches_AnAutomationsPost_NeverDoes() =>
        Assert.False(AnythingIn(Deploys).Matches(Deploys, null, "failed", 30, "automation", causedByARun: false));

    [Fact]
    public void KeyOf_ByCommit_IsThePostsFirstCommitLikeWord() =>
        Assert.Equal("7b41e0d", (FailedDeploysByCi() with { GroupBy = "commit" }).KeyOf("Deploy of checkout-app 7b41e0d to production failed (run 8813)", CheckoutAppCi));

    [Fact]
    public void KeyOf_ByCommit_PassesOverAWordOfHexLettersOnly() =>
        Assert.Null((FailedDeploysByCi() with { GroupBy = "commit" }).KeyOf("The deploy was defaced and failed", CheckoutAppCi));

    [Fact]
    public void KeyOf_ByAuthor_IsTheAuthor() =>
        Assert.Equal("author:20", (FailedDeploysByCi() with { GroupBy = "author" }).KeyOf("failed", CheckoutAppCi));

    [Fact]
    public void KeyOf_WithoutGrouping_IsNone() =>
        Assert.Null(FailedDeploysByCi().KeyOf("Deploy of 7b41e0d failed", CheckoutAppCi));
}
