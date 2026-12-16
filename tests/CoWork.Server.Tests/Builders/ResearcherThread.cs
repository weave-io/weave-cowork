using Dapper;

namespace CoWork.Server.Tests;

/// <summary>A thread someone started with the researcher team agent: its sandbox is running and the runner inside has the first message.
/// The thread token is what the researcher's harness calls CoWork's tools with.</summary>
public sealed record ResearcherThread(TeamAgentWorld W, long Thread, FakeSandbox Box) : IAsyncDisposable
{
    public string Token => Box.Spec.ThreadToken;
    /// <summary>What the runner in the sandbox was sent first: the opening post, and what the harness session starts with.</summary>
    public CoWork.Contracts.DeliverMessage? First { get; init; }

    /// <summary><paramref name="who"/> asks the researcher <paramref name="text"/> in #checkout-app, in <paramref name="w"/> or a new world.</summary>
    public static async Task<ResearcherThread> StartedBy(Func<TeamAgentWorld, Person> who, string text, TeamAgentWorld? w = null)
    {
        w ??= await TeamAgentWorld.ResearcherInCheckoutApp();
        var (thread, create) = await w.Ask(who(w), text);
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, thread, box) { First = await box.NextDelivery() };
    }

    /// <summary>Sam has said what finance wants in #checkout-app and Alex has a private #leads (the researcher isn't in it) with the budget in
    /// it; then Rosa asks the researcher what finance wants.</summary>
    public static async Task<ResearcherThread> AfterSamsNoteAndAPrivateLeadsChannel()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Sam.Post(w.Channel, "Finance wants partial refunds by January. Our tax step rounds per line.");
        var leads = await w.Alex.Channel("leads", priv: true);
        await w.Alex.Post(leads, "The Q4 budget for refunds is 40k.");
        return await StartedBy(x => x.Rosa, "@researcher what does finance want? Then resolve this.", w);
    }

    /// <summary>The researcher resolves the thread with the outcome "What finance wants" and its turn ends.</summary>
    public async Task Resolve()
    {
        await Box.Say("Finance wants partial refunds by January.");
        await McpCall.Tool(W.App, Token, "cowork_resolve_thread", new { title = "What finance wants", summary = "- Partial refunds by January.\n- The tax step rounds per line, so refunds drift by a cent." });
        await Box.End();
        await Wait.Until(() => W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
    }

    public async ValueTask DisposeAsync() { await Box.DisposeAsync(); await W.DisposeAsync(); }
}
