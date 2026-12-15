using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>Post as a service: a job posts with its own OIDC token, checked against its issuer's keys and the claims a service matches. Nothing
/// is stored for it, and a refusal says why.</summary>
public class ServicePostTests
{
    [Fact]
    public async Task PostAsAService_WithADeployJobsTokenFromMain_PostsInDeploysAsTheService()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d to staging");

        r.EnsureSuccessStatusCode();
        var posts = await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Deploys}/posts");
        var post = posts.EnumerateArray().Single();
        Assert.Equal(("Deployed checkout-app 7b41e0d to staging", w.CheckoutAppCi), (post.GetProperty("body").GetString(), post.GetProperty("authorId").GetInt64()));
    }

    /// <summary>Decided 15 December 2026: a service's @-mention of a person reaches that person's mentions (it still starts no agent).</summary>
    [Fact]
    public async Task PostAsAService_MentioningAPerson_IsAnUnreadMentionForThem()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        (await w.Post(w.MainBranchToken(), "deploys", "Deploy of checkout-app 7b41e0d failed at migrate @rosa")).EnsureSuccessStatusCode();

        await w.App.SettleViews();
        Assert.Equal(1, (await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/unread")).GetProperty("mentions").GetInt64());
    }

    [Fact]
    public async Task PostAsAService_WithADeployJobsToken_SaysWhichWorkflowAndRefItCameFrom()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d to staging");

        var post = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/channels/{w.Deploys}/posts")).EnumerateArray().Single();
        var from = post.GetProperty("meta").GetProperty("service");
        Assert.Equal(("deploy.yml", "refs/heads/main", "8813"), (from.GetProperty("workflow").GetString(), from.GetProperty("ref").GetString(), from.GetProperty("run").GetString()));
    }

    [Fact]
    public async Task PostAsAService_IsAnOrdinaryMessagePostedWithTheServiceAsItsAuthor()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d to staging");

        var posted = Assert.Single(w.App.Events("MessagePosted"));
        Assert.Equal(($"channel-{w.Deploys}", w.CheckoutAppCi), (posted.StreamId, posted.ActorId));
    }

    [Fact]
    public async Task PostAsAService_FromAPullRequestsRun_IsRefusedBecauseItsRefDoesntMatch()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.PullRequestToken(), "deploys", "Deployed checkout-app 51c0aa9 to staging");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("ref refs/pull/88/merge doesn't match refs/heads/main", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostAsAService_FromAPullRequestsRun_PostsNothing()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.PullRequestToken(), "deploys", "Deployed checkout-app 51c0aa9 to staging");

        Assert.Empty(w.App.Events("MessagePosted"));
    }

    [Fact]
    public async Task PostAsAService_FromAPullRequestsRun_IsRecordedForTheAdminWithTheReason()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.PullRequestToken(), "deploys", "Deployed checkout-app 51c0aa9 to staging");

        var signIn = (await w.AsAdminSeesIt()).GetProperty("recent").EnumerateArray().Single();
        Assert.Equal((false, "ref refs/pull/88/merge doesn't match refs/heads/main"), (signIn.GetProperty("ok").GetBoolean(), signIn.GetProperty("reason").GetString()));
    }

    [Fact]
    public async Task ServiceRefused_NeverHoldsTheToken()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var token = w.PullRequestToken();

        await w.Post(token, "deploys", "Deployed checkout-app 51c0aa9 to staging");

        var refused = Assert.Single(w.App.Events("ServiceRefused"));
        Assert.DoesNotContain(token.Split('.')[2], refused.Data.GetRawText());
    }

    [Fact]
    public async Task PostAsAService_InAChannelTheAdminDidntName_IsRefused()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.MainBranchToken(), "checkout-app", "Deployed checkout-app 7b41e0d to staging");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("it may not post in #checkout-app", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostAsAService_ForAnotherServersAudience_IsRefused()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.Ci.TokenFor(ServicesWorld.DeployOnMain(), "https://elsewhere.lumen.test"), "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Contains("its audience https://elsewhere.lumen.test, not https://cowork.lumen.test", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostAsAService_WithAnExpiredToken_IsUnauthorized()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.Ci.TokenFor(ServicesWorld.DeployOnMain(), ServicesWorld.Audience, lifetime: TimeSpan.FromMinutes(-10)), "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Contains("The token has expired.", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostAsAService_SignedWithAKeyTheIssuerDoesntPublish_IsUnauthorized()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.Ci.TokenFor(ServicesWorld.DeployOnMain(), ServicesWorld.Audience, signedWith: FakeCiIssuer.ForgedKey), "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_SignedWithAKeyTheIssuerDoesntPublish_IsNotRecorded()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.Ci.TokenFor(ServicesWorld.DeployOnMain(), ServicesWorld.Audience, signedWith: FakeCiIssuer.ForgedKey), "deploys", "Deployed");

        Assert.Empty(w.App.Events("ServiceRefused", "MessagePosted"));
    }

    [Fact]
    public async Task PostAsAService_WithoutAToken_IsUnauthorized()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(null, "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_FromAnIssuerNoServiceTrusts_IsUnauthorized()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var stranger = new FakeCiIssuer("https://ci.elsewhere.test");

        var r = await w.Post(stranger.TokenFor(ServicesWorld.DeployOnMain(), ServicesWorld.Audience), "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_AfterTheIssuerRotatesItsKeys_ReadsTheKeysAgain()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Post(w.MainBranchToken(), "deploys", "Deployed 7b41e0d")).EnsureSuccessStatusCode();
        w.Ci.RotateKeys();

        var r = await w.Post(w.MainBranchToken(), "deploys", "Deployed 2e8d4b7");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_MentioningAnAgent_StartsNoThread()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var fixer = await FakeRunner.Enrol(w.App, w.Alex, "fixer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Deploys}/members/{fixer.AgentId}", null)).EnsureSuccessStatusCode();
        await fixer.Connect();

        (await w.Post(w.MainBranchToken(), "deploys", "@fixer the deploy of 7b41e0d failed at migrate")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.Events("ThreadStarted", "AgentJoinedThread", "MessageDelivered"));
        await fixer.DisposeAsync();
    }

    [Fact]
    public async Task PostAsAService_ThatWasRemoved_IsUnauthorized()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Alex.Http.DeleteAsync($"/api/services/{w.CheckoutAppCi}")).EnsureSuccessStatusCode();

        var r = await w.Post(w.MainBranchToken(), "deploys", "Deployed");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_ThatPosted_IsInRecentSignInsWithItsRun()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d to staging");

        var signIn = (await w.AsAdminSeesIt()).GetProperty("recent").EnumerateArray().Single();
        Assert.Equal((true, "deploys", "8813"), (signIn.GetProperty("ok").GetBoolean(), signIn.GetProperty("channel").GetString(), signIn.GetProperty("said").GetProperty("run").GetString()));
    }

    [Fact]
    public async Task PostAsAService_WithAGitHubActionsPresetsToken_MatchesTheWorkflowFileInItsWorkflowRef()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys(preset: "github-actions", issuer: "https://token.actions.githubusercontent.com");
        var token = w.Ci.TokenFor(new Dictionary<string, object>
        {
            ["repository"] = "lumen/checkout-app", ["ref"] = "refs/heads/main", ["run_id"] = "8813",
            ["workflow_ref"] = "lumen/checkout-app/.github/workflows/deploy.yml@refs/heads/main",
        }, ServicesWorld.Audience);

        var r = await w.Post(token, "deploys", "Deployed checkout-app 7b41e0d to production");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_SentAgainWithTheSameClientId_IsTheSamePost()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        var first = await (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2")).Content.ReadFromJsonAsync<JsonElement>();

        var again = await (await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(first.GetProperty("postId").GetInt64(), again.GetProperty("postId").GetInt64());
    }

    [Fact]
    public async Task PostAsAService_SentAgainWithTheSameClientId_PostsOnce()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2");

        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2");

        Assert.Single(w.App.Events("MessagePosted"));
    }

    [Fact]
    public async Task PostAsAService_WithAnotherClientId_IsAnotherPost()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2");

        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-2-a1b2");

        Assert.Equal(2, w.App.Events("MessagePosted").Count);
    }

    [Fact]
    public async Task PostAsAService_WithTheSameClientIdInAnotherChannel_IsAConflict()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();
        (await w.Alex.Http.PutAsJsonAsync($"/api/services/{w.CheckoutAppCi}", ServicesWorld.CheckoutAppCiAsEntered("any", FakeCiIssuer.Address, w.Deploys, w.CheckoutApp))).EnsureSuccessStatusCode();
        await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", "8813-1-a1b2");

        var r = await w.Post(w.MainBranchToken(), "checkout-app", "Deployed checkout-app 7b41e0d", "8813-1-a1b2");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task PostAsAService_WithAClientIdLongerThan64Characters_IsRefused()
    {
        using var w = await ServicesWorld.CheckoutAppCiPostingInDeploys();

        var r = await w.Post(w.MainBranchToken(), "deploys", "Deployed checkout-app 7b41e0d", new string('a', 65));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
}
