using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Who answers a team agent's ask: whoever started the thread, and a project lead only once they have had their time
/// (<see cref="Dispatcher.LeadAfterMs"/>, 30 minutes). Everyone else sees that it's waiting.
/// </summary>
public class SandboxAskTests
{
    /// <summary>Rosa asked the researcher to run the tests; its harness asks to run <c>bun test</c>.</summary>
    static async Task<(long AskId, FakeSandbox Box)> AnAskInRosasThread(TeamAgentWorld w, string requestId = "r1", string title = "run bun test")
    {
        var (thread, _, box) = await w.ASandboxInATurn(w.Rosa, "@researcher run the tests");
        await box.Conn.InvokeAsync("RequestPermission", new PermissionRequestMsg(thread, requestId, title, new[] { new PermissionOption("allow", "Allow once", "allow_once") }));
        return (w.Scalar<long>("SELECT MAX(id) FROM posts WHERE kind='ask'"), box);
    }

    static Task<HttpResponseMessage> Answer(Person who, long askId, string? optionId) => who.Http.PostAsJsonAsync($"/api/posts/{askId}/answer", new { optionId });

    [Fact]
    public async Task Ask_FromATeamAgent_GoesToWhoeverStartedTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        Assert.Equal(w.Rosa.Id, w.Card(askId).GetProperty("ownerId").GetInt64());
    }

    [Fact]
    public async Task Ask_FromATeamAgent_SaysWhoMadeTheTeamAgent()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        Assert.Equal(w.Alex.Id, w.Card(askId).GetProperty("agentOwnerId").GetInt64());
    }

    [Fact]
    public async Task Ask_FromATeamAgent_NamesTheProjectsLeads()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        Assert.Equal(new[] { w.Alex.Id }, w.Card(askId).GetProperty("leadIds").EnumerateArray().Select(x => x.GetInt64()));
    }

    [Fact]
    public async Task Answer_ByALeadBeforeTheWait_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        var res = await Answer(w.Alex, askId, "allow");          // Alex made the team agent and leads the project, but it isn't his to answer yet

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Answer_BySomeoneElseInTheProject_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        var res = await Answer(w.Sam, askId, "allow");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Answer_ByWhoeverStartedTheThread_ReachesTheSandbox()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        (await Answer(w.Rosa, askId, "allow")).EnsureSuccessStatusCode();

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        Assert.Equal("allow", (await box.Answers.Reader.ReadAsync(cts.Token)).OptionId);
    }

    [Fact]
    public async Task Answer_ByWhoeverStartedTheThread_IsRecordedAsTheirs()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (askId, box) = await AnAskInRosasThread(w);
        await using var _ = box;

        (await Answer(w.Rosa, askId, "allow")).EnsureSuccessStatusCode();

        Assert.Equal(w.Rosa.Id, w.Scalar<long>("SELECT actor_id FROM events WHERE type='PermissionGranted'"));
    }

    [Fact]
    public async Task Answer_ByALeadAfterTheWait_IsRecordedAsTheirs()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var wait = Dispatcher.LeadAfterMs;
        try
        {
            Dispatcher.LeadAfterMs = 0;                       // Rosa has had her time
            var (askId, box) = await AnAskInRosasThread(w, "r2", "run bun build");
            await using var _ = box;

            (await Answer(w.Alex, askId, null)).EnsureSuccessStatusCode();

            Assert.Equal(w.Alex.Id, w.Scalar<long>("SELECT actor_id FROM events WHERE type='PermissionDenied'"));
        }
        finally { Dispatcher.LeadAfterMs = wait; }
    }
}
