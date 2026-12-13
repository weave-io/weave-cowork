using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace CoWork.Server.Tests;

/// <summary>The throwaway server every test starts. A server that outlives its test keeps its services, its database's page cache and its timers in
/// the test process, so each test after it runs a little slower and the whole run grows past CI's time limit.</summary>
public class TestAppTests
{
    [Fact]
    public async Task Dispose_AfterPeopleSignedInAndPosted_LeavesNothingThatKeepsTheServerAlive()
    {
        SqliteTimerWithoutAServer();

        var server = await AServerThatWasUsedAndDisposed();

        Assert.False(Collected(server).IsAlive);
    }

    /// <summary>Starts a server, signs Alex in, posts and disposes it; returns only a weak reference, so nothing on this stack holds it.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    static async Task<WeakReference> AServerThatWasUsedAndDisposed()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        await alex.Post(await alex.Channel("checkout-app"), "Morning all");
        app.Dispose();
        return new WeakReference(app);
    }

    static WeakReference Collected(WeakReference r)
    {
        for (var i = 0; i < 3 && r.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        return r;
    }

    /// <summary>Microsoft.Data.Sqlite starts one timer for all its pools the first time any pool is made, and that timer keeps the execution context
    /// it was started in, for the life of the process. Made here, outside any server's context, it can't be what holds the server.</summary>
    static void SqliteTimerWithoutAServer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cowork-test-{Guid.NewGuid():N}.db");
        using (ExecutionContext.SuppressFlow())
        using (var c = new SqliteConnection($"Data Source={path}")) c.Open();
        SqliteConnection.ClearAllPools();
        File.Delete(path);
    }
}
