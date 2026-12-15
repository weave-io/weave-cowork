namespace CoWork.Server;

/// <summary>
/// Access's automations (Connections), each working through a view and sending commands:
/// <list type="bullet">
/// <item>Access decisions: an ask that was answered and isn't decided (Access waiting for an answer) → Decide access; the agent is then sent
/// the news (Delivery: Send prompt).</item>
/// <item>Access ends: access granted to a task that is over, or through a connection that was removed (Access per task) → End access.</item>
/// </list>
/// They wake when the events their views follow are committed, and every few seconds besides, so a restart or a missed wake loses nothing.
/// (Access asks runs inline in Request access: the ask is in the same commit as the request.)
/// </summary>
public sealed class AccessAutomations(TaskAccess access, Delivery delivery, IEventStore store, ILogger<AccessAutomations> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(5);
    static readonly HashSet<string> Wakers = ["PermissionGranted", "PermissionDenied", "ThreadResolved", "ConnectionRemoved"];
    readonly SemaphoreSlim _wake = new(0);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => Wakers.Contains(e.Type))) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var agent in access.DecideAnswered()) await delivery.SendPrompts(agent);
                access.EndWhatIsOver();
            }
            catch (Exception e) { log.LogWarning(e, "access automations couldn't run"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
