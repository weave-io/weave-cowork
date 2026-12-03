using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Budgets: the gateway stops a thread at its project's cap, in tokens or dollars, per thread or for the month; it says why once in the turn,
/// and a lead can raise a thread's cap. The pretend provider charges 127 tokens and $0.0012 a call.
/// </summary>
public class BudgetTests
{
    /// <summary>The model provider is set, the project has <paramref name="budget"/>, and Rosa's sandbox is in its turn with a gateway client.</summary>
    sealed class ASandboxCallingModels(TeamAgentWorld w, FakeUpstream provider, FakeSandbox box, long thread, HttpClient gateway) : IAsyncDisposable
    {
        int _counted;
        public FakeUpstream Provider => provider;
        public FakeSandbox Box => box;
        public long Thread => thread;

        public static async Task<ASandboxCallingModels> With(TeamAgentWorld w, object budget)
        {
            var up = await w.AModelProvider();
            (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/budget", budget)).EnsureSuccessStatusCode();
            var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher compare three tax APIs");
            return new ASandboxCallingModels(w, up, box, thread, w.App.ClientWith(spec.ThreadToken));
        }

        public Task<HttpResponseMessage> Call() => gateway.CallModel();

        /// <summary>Calls the model <paramref name="times"/> times, each answered and counted before the next.</summary>
        public async Task CallCounted(int times)
        {
            for (var i = 0; i < times; i++)
            {
                var r = await Call();
                r.EnsureSuccessStatusCode();
                await r.Content.ReadAsStringAsync();
                var expected = ++_counted;
                await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'") == expected, "the usage");
            }
        }

        public async ValueTask DisposeAsync() { await box.DisposeAsync(); await provider.DisposeAsync(); }
    }

    /// <summary>A thread cap of 200 tokens, and two calls (254 tokens): the thread is at its cap.</summary>
    static async Task<ASandboxCallingModels> AThreadAtItsTokenCap(TeamAgentWorld w)
    {
        var s = await ASandboxCallingModels.With(w, new { threadTokens = 200, monthTokens = 100_000 });
        await s.CallCounted(2);
        return s;
    }

    static async Task<string> ErrorOf(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("message").GetString()!;

    [Fact]
    public async Task BudgetSettings_ByAContributor_AreForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/budget", new { threadTokens = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsTokenCap_AreRefusedWithPaymentRequired()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        var res = await s.Call();

        Assert.Equal((HttpStatusCode)402, res.StatusCode);
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsTokenCap_SayTheCapAndThatALeadCanRaiseIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        var res = await s.Call();

        Assert.Equal("Reached this thread's cap of 200 tokens. A lead can raise it.", await ErrorOf(res));
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsTokenCap_KeepBeingRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);
        await s.Call();

        var again = await s.Call();

        Assert.Equal((HttpStatusCode)402, again.StatusCode);
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsTokenCap_DoNotReachTheProvider()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        await s.Call();
        await s.Call();

        Assert.Equal(2, s.Provider.Seen.Count);
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsTokenCap_SaySoOnceInTheTurn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        await s.Call();
        await s.Call();

        Assert.Equal(1, w.Count("SELECT COUNT(*) FROM events WHERE type='BudgetReached'"));
    }

    [Fact]
    public async Task BudgetReached_PostsANoticeFromTheTeamAgentInTheThread()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        await s.Call();

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM posts WHERE kind='notice'") == 1, "the notice");
        Assert.Equal(("Reached this thread's cap of 200 tokens. A lead can raise it.", w.ResearcherId),
            w.App.Sql().QueryFirst<(string, long)>("SELECT body, author_id FROM posts WHERE kind='notice'"));
    }

    [Fact]
    public async Task BudgetReached_NoticeNamesTheLeadsWhoCanRaiseIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);

        await s.Call();

        var meta = await Wait.For(() => w.Scalar<string>("SELECT meta FROM posts WHERE kind='notice'"), "the notice");
        Assert.Equal(new[] { w.Alex.Id }, JsonDocument.Parse(meta).RootElement.GetProperty("leadIds").EnumerateArray().Select(x => x.GetInt64()));
    }

    [Fact]
    public async Task TurnError_WithTheGatewaysCapWords_DoesNotFailTheTurnAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);
        await s.Call();

        // the harness fails its prompt with the gateway's words: that isn't said a second time
        await s.Box.Conn.InvokeAsync("Stream", new StreamEvent(s.Thread, StreamKinds.Error, "Internal error: Reached this thread's cap of 200 tokens. A lead can raise it."));
        await s.Box.End();

        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn's end");
        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM events WHERE type='TurnFailed'"));
    }

    [Fact]
    public async Task RaiseThreadCap_ByAContributor_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);
        await s.Call();

        var res = await w.Rosa.Http.PostAsync($"/api/threads/{s.Thread}/budget/raise", null);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task RaiseThreadCap_ByALead_SaysTheThreadsNewCap()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);
        await s.Call();

        (await w.Alex.Http.PostAsync($"/api/threads/{s.Thread}/budget/raise", null)).EnsureSuccessStatusCode();

        Assert.Equal("raised this thread's cap to 400 tokens.", w.Scalar<string>("SELECT body FROM posts WHERE kind='notice' ORDER BY id DESC LIMIT 1"));
    }

    [Fact]
    public async Task RaiseThreadCap_ByALead_LetsTheThreadCallTheModelAgain()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AThreadAtItsTokenCap(w);
        await s.Call();
        (await w.Alex.Http.PostAsync($"/api/threads/{s.Thread}/budget/raise", null)).EnsureSuccessStatusCode();

        var res = await s.Call();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task ChatCompletions_AtTheProjectsMonthlyCap_SayTheCapAndWhereALeadCanRaiseIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await ASandboxCallingModels.With(w, new { threadTokens = 100_000, monthTokens = 400 });
        await s.CallCounted(4);                                 // 508 tokens this month

        var res = await s.Call();

        Assert.Matches(@"^Reached Checkout app's cap of 400 tokens for \w+\. A lead can raise it in the project's settings\.$", await ErrorOf(res));
    }

    [Fact]
    public async Task ChatCompletions_AtTheThreadsDollarCap_SayTheCap()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await ASandboxCallingModels.With(w, new { threadUsd = 0.004 });
        await s.CallCounted(4);                                 // $0.0048, past the cap, when the provider reports cost

        var res = await s.Call();

        Assert.Equal("Reached this thread's cap of $0.004. A lead can raise it.", await ErrorOf(res));
    }

    [Fact]
    public async Task ProjectSettings_ShowTheTokensUsedAndThatTheProviderReportsCost()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await ASandboxCallingModels.With(w, new { threadTokens = 200 });
        await s.CallCounted(1);

        var budget = (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}")).GetProperty("locked").GetProperty("budget");

        Assert.Equal((127L, true), (budget.GetProperty("usedTokens").GetInt64(), budget.GetProperty("costReported").GetBoolean()));
    }

    [Fact]
    public async Task ProjectSettings_ShowTheUsageByAgent()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await ASandboxCallingModels.With(w, new { threadTokens = 200 });
        await s.CallCounted(1);

        var budget = (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/projects/{w.ProjectId}")).GetProperty("locked").GetProperty("budget");

        Assert.Equal("researcher", budget.GetProperty("byAgent")[0].GetProperty("handle").GetString());
    }
}
