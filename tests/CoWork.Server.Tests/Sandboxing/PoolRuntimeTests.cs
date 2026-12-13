using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// A pool says which runtime its sandboxes run on when it connects (access on demand, decision 9: the podman pool defaults to gVisor's runsc),
/// and the server records it with the pool. A pool from before says nothing, and keeps working.
/// </summary>
public class PoolRuntimeTests
{
    static string? RuntimeOf(TeamAgentWorld w) => w.App.Sql().ExecuteScalar<string?>("SELECT runtime FROM pools WHERE id=@id", new { id = w.Pool.PoolId });

    static async Task ThePoolReconnects(TeamAgentWorld w, string? saying)
    {
        await w.Pool.GoOffline();
        await w.Pool.ComeBack(runtime: saying);
    }

    [Fact]
    public async Task Hello_FromAPoolUnderGVisor_RecordsRunscAsThePoolsRuntime()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ThePoolReconnects(w, saying: "runsc");

        Assert.Equal("runsc", RuntimeOf(w));
    }

    [Fact]
    public async Task Hello_FromAPoolWhoseAdminChoseCrun_RecordsCrun()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await ThePoolReconnects(w, saying: "crun");

        Assert.Equal("crun", RuntimeOf(w));
    }

    [Fact]
    public async Task Hello_FromAnOlderPoolThatSaysNoRuntime_LeavesItsRuntimeUnknown()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ThePoolReconnects(w, saying: "runsc");

        await ThePoolReconnects(w, saying: null);

        Assert.Null(RuntimeOf(w));
    }

    [Fact]
    public async Task Hello_FromAnOlderPoolThatSaysNoRuntime_IsStillAskedToStartSandboxes()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await ThePoolReconnects(w, saying: null);

        var thread = (await w.Rosa.Post(w.Channel, "@researcher compare the refund totals")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();

        Assert.Equal(thread, create.Spec.ThreadId);
    }
}
