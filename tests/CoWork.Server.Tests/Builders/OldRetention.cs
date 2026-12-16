using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Before thread archive (16 December 2026) the server deleted a done thread's stopped sandbox 7 days after it was resolved, and the
/// thread stayed open to replies. Servers keep those streams: a SandboxDeleteRequested with the retention time, in a thread nobody archived.</summary>
public static class OldRetention
{
    /// <summary>The old retention deleted the stopped sandbox's volume: SandboxDeleteRequested as it was stored then, and the pool's answer.</summary>
    public static async Task VolumeDeleted(TeamAgentWorld w, SandboxSpec stopped)
    {
        await DeleteRequested(w, stopped);
        await w.Pool.Report(stopped.SandboxId, SandboxStates.Deleted);
        await Wait.Until(() => w.App.Sql().ExecuteScalar<string>("SELECT state FROM sandboxes WHERE id=@id", new { id = Sandboxes.Parse(stopped.SandboxId) }) == "deleted", "the volume to be deleted");
    }

    /// <summary>The old retention asked for the stopped sandbox's volume to go; the pool hasn't answered yet.</summary>
    public static Task DeleteRequested(TeamAgentWorld w, SandboxSpec stopped)
    {
        var id = Sandboxes.Parse(stopped.SandboxId)!.Value;
        var (agent, pool, by) = w.App.Sql().QueryFirst<(long, long, long?)>("SELECT agent_id, pool_id, requested_by FROM sandboxes WHERE id=@id", new { id });
        w.App.Services.GetRequiredService<IEventStore>().Append([new NewEvent($"thread-{stopped.ThreadId}", "SandboxDeleteRequested",
            new { sandboxId = id, agentId = agent, poolId = pool, retentionSeconds = 7 * 24 * 3600 }, agent, by)]);
        return Task.CompletedTask;
    }
}
