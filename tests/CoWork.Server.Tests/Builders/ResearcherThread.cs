using Dapper;
using Microsoft.Extensions.DependencyInjection;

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

    /// <summary>The researcher resolves the thread with the outcome "What finance wants" and its turn ends. Once it has ended, the server stops
    /// the done thread's sandbox (<see cref="Sandboxes.StopDone"/>, every second) and its thread token stops working, so a step that calls CoWork
    /// with <see cref="Token"/> after the thread was resolved resolves it with <see cref="ResolveInItsTurn"/> instead.</summary>
    public async Task Resolve()
    {
        await ResolveInItsTurn();
        await Box.End();
        await Wait.Until(() => W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn");
    }

    /// <summary>The researcher resolves the thread with the outcome "What finance wants", and its turn is still open: what it calls next with
    /// <see cref="Token"/> it calls from inside the turn that resolved the thread, while its sandbox still runs.</summary>
    public async Task ResolveInItsTurn()
    {
        await Box.Say("Finance wants partial refunds by January.");
        var (_, error) = await McpCall.Tool(W.App, Token, "cowork_resolve_thread", new { title = "What finance wants", summary = "- Partial refunds by January.\n- The tax step rounds per line, so refunds drift by a cent." });
        Assert.False(error);
    }

    /// <summary>The researcher's turn ends, and CoWork archives the thread, as its timers do for a quiet one: from then on it's read only. What
    /// the researcher asks for afterwards goes to the commands themselves (an archived thread's sandbox stops, and its thread token with it, on
    /// the server's own time).</summary>
    public async Task Archive()
    {
        await Box.End();
        await Wait.Until(() => W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") >= 1, "the researcher's turn to end");
        W.App.Services.GetRequiredService<IEventStore>().Append(ctx =>
        {
            var batch = new Batch();
            Assert.Null(ThreadCommands.ArchiveThread(ctx, batch, Thread, null, "quiet"));
            return batch.Events;
        });
    }

    public async ValueTask DisposeAsync() { await Box.DisposeAsync(); await W.DisposeAsync(); }
}
