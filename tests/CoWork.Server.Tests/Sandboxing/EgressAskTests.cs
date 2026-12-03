using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A host off the project's network list: the egress proxy refuses it and the server asks whoever started the thread. Allowing it once or for the
/// thread tells the egress proxy and the agent; "for this thread" is remembered when the sandbox starts again; denying is recorded.
/// </summary>
public class EgressAskTests
{
    /// <summary>Rosa's sandbox is in its turn and the egress proxy refused <paramref name="host"/>: an ask card is waiting.</summary>
    static async Task<(SandboxSpec Spec, FakeSandbox Box, long AskId)> AnEgressAsk(TeamAgentWorld w, string host = "example.com")
    {
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, $"@researcher what does {host} say?");
        var askId = await AskAfterRefusing(w, spec, host, 1);
        return (spec, box, askId);
    }

    /// <summary>The egress proxy refuses <paramref name="host"/> and the <paramref name="nth"/> ask card appears.</summary>
    static async Task<long> AskAfterRefusing(TeamAgentWorld w, SandboxSpec spec, string host, int nth)
    {
        await w.Pool.Refused(spec.SandboxId, host);
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='ask'") == nth, "the ask");
        return w.Scalar<long>("SELECT MAX(id) FROM posts WHERE kind='ask'");
    }

    static Task<HttpResponseMessage> Answer(Person who, long askId, string optionId) => who.Http.PostAsJsonAsync($"/api/posts/{askId}/answer", new { optionId });

    [Fact]
    public async Task EgressRefused_ForAHostOffTheList_PostsAnAskToReachIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does example.com say?");
        await using var _ = box;

        var askId = await AskAfterRefusing(w, spec, "example.com", 1);

        Assert.Equal(("reach example.com", "example.com"), (w.Scalar<string>("SELECT body FROM posts WHERE id=@askId", new { askId }), w.Card(askId).GetProperty("host").GetString()));
    }

    [Fact]
    public async Task EgressRefused_ForAHostOffTheList_AsksWhoeverStartedTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        Assert.Equal(w.Rosa.Id, w.Card(askId).GetProperty("ownerId").GetInt64());
    }

    [Fact]
    public async Task EgressRefused_ForAHostOffTheList_SaysWhyItAsks()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        Assert.Equal("It isn't on Checkout app's network list. Asked by researcher, for Rosa's thread.", w.Card(askId).GetProperty("why").GetString());
    }

    [Fact]
    public async Task EgressRefused_ForAHostOffTheList_OffersOnceForTheThreadOrDeny()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        Assert.Equal(new[] { "once", "thread", "deny" }, w.Card(askId).GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task EgressRefused_ForAHostOffTheList_IsRecordedOnBehalfOfWhoeverStartedTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (_, box, _) = await AnEgressAsk(w);
        await using var _ = box;

        Assert.Equal(w.Rosa.Id, w.Scalar<long>("SELECT on_behalf_of FROM events WHERE type='EgressRefused'"));
    }

    [Fact]
    public async Task EgressRefused_TwiceForTheSameHost_AsksOnce()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does example.com say?");
        await using var _ = box;

        await w.Pool.Refused(spec.SandboxId, "Example.com.");
        await w.Pool.Refused(spec.SandboxId, "example.com");

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='EgressRefused'") == 1, "the ask");
        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task EgressRefused_FromAPoolThatWasNotGivenTheSandbox_AsksNothing()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does example.com say?");
        await using var _ = box;
        await using var other = await FakePool.Enrol(w.App, w.Alex);

        await other.Refused(spec.SandboxId, "evil.example");
        await AskAfterRefusing(w, spec, "example.com", 1);         // the sandbox's own pool: this one is asked

        Assert.Equal(new[] { "reach example.com" }, w.App.Sql().Query<string>("SELECT body FROM posts WHERE kind='ask'"));
    }

    [Fact]
    public async Task Answer_ToAnEgressAskByALead_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        var res = await Answer(w.Alex, askId, "once");          // Alex leads the project, but it's Rosa's to answer

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Answer_Once_TellsTheEgressProxyToAllowTheHostOnce()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (spec, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        (await Answer(w.Rosa, askId, "once")).EnsureSuccessStatusCode();

        var allow = await w.Pool.Next<AllowEgress>();
        Assert.Equal((spec.SandboxId, "example.com", true), (allow.SandboxId, allow.Host, allow.Once));
    }

    [Fact]
    public async Task Answer_Once_IsRecordedAsTheirs()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, box, askId) = await AnEgressAsk(w);
        await using var _ = box;

        (await Answer(w.Rosa, askId, "once")).EnsureSuccessStatusCode();

        Assert.Equal(w.Rosa.Id, w.Scalar<long>("SELECT actor_id FROM events WHERE type='EgressAllowed'"));
    }

    [Fact]
    public async Task Answer_Once_TellsTheAgentToTryAgainAfterItsTurn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (spec, box, askId) = await AnEgressAsk(w);
        await using var _ = box;
        (await Answer(w.Rosa, askId, "once")).EnsureSuccessStatusCode();

        await box.Say("I couldn't reach example.com."); await box.End();

        var again = await box.NextDelivery();                     // a system message in the session
        Assert.Equal(spec.ThreadId, again.ThreadId);
        Assert.Equal($"<cowork-system thread=\"{spec.ThreadId}\">Rosa allowed example.com once. Try again.</cowork-system>", again.Text);
    }

    [Fact]
    public async Task Answer_ForThisThread_TellsTheEgressProxyToAllowTheHostBeyondOnce()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, box, askId) = await AnEgressAsk(w, "docs.levy.example");
        await using var _ = box;

        (await Answer(w.Rosa, askId, "thread")).EnsureSuccessStatusCode();

        Assert.False((await w.Pool.Next<AllowEgress>()).Once);
    }

    [Fact]
    public async Task Resume_AfterAHostWasAllowedForTheThread_HasItInTheNetworkRules()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (spec, box, askId) = await AnEgressAsk(w, "docs.levy.example");
        await using (box)
        {
            (await Answer(w.Rosa, askId, "thread")).EnsureSuccessStatusCode();
            await w.Pool.Next<AllowEgress>();
            await box.End();
            await box.NextDelivery();                             // "Try again"
            await box.End();
        }
        await w.Suspended(spec);

        await w.Rosa.Post(w.Channel, "@researcher once more", spec.ThreadId);

        Assert.Contains("docs.levy.example", (await w.Pool.Next<ResumeSandbox>()).Spec.Network.Rules[1].Hosts);
    }

    [Fact]
    public async Task Resume_AfterAHostWasAllowedOnce_LeavesItOutOfTheNetworkRules()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (spec, box, askId) = await AnEgressAsk(w);
        await using (box)
        {
            (await Answer(w.Rosa, askId, "once")).EnsureSuccessStatusCode();
            await w.Pool.Next<AllowEgress>();
            await box.End();
            await box.NextDelivery();                             // "Try again"
            await box.End();
        }
        await w.Suspended(spec);

        await w.Rosa.Post(w.Channel, "@researcher once more", spec.ThreadId);

        Assert.DoesNotContain("example.com", (await w.Pool.Next<ResumeSandbox>()).Spec.Network.Rules[1].Hosts);
    }

    [Fact]
    public async Task Answer_Deny_MarksTheAskDenied()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, box, askId) = await AnEgressAsk(w, "tracker.example");
        await using var _ = box;

        (await Answer(w.Rosa, askId, "deny")).EnsureSuccessStatusCode();

        Assert.Equal("denied", w.Card(askId).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Answer_Deny_IsRecorded()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, box, askId) = await AnEgressAsk(w, "tracker.example");
        await using var _ = box;

        (await Answer(w.Rosa, askId, "deny")).EnsureSuccessStatusCode();

        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM events WHERE type='EgressDenied'"));
    }
}
