using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A runner saves each thread's harness session, so a restarted runner (a new adapter, a new harness process, the same state file)
/// loads it instead of starting over.</summary>
public class SavedHarnessSessionTests
{
    static string AStorePath() => Path.Combine(Path.GetTempPath(), $"cw-{Guid.NewGuid():N}", "sessions.json");

    static DeliverMessage AMessage(long thread, string text) =>
        new(1, thread, 1, "reviewer", "Be brief.", FakeHarness.Command(), Path.GetTempPath(), text);

    /// <summary>A runner that had one turn in thread 1, saved in the store at <paramref name="path"/>, and has stopped.</summary>
    static async Task ARunnerThatHadATurn(string path)
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, new SessionStore(path));
        await sink.Turn(adapter, AMessage(1, "ECHO before"));
    }

    /// <summary>A restarted runner's sink, after a turn in thread 1.</summary>
    static async Task<RecordingSink> ARestartedRunnersTurn(string path)
    {
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, new SessionStore(path));
        await sink.Turn(adapter, AMessage(1, "ECHO after"));
        return sink;
    }

    [Fact]
    public async Task Deliver_WithASessionStore_SavesTheThreadsHarnessSession()
    {
        var path = AStorePath();

        await ARunnerThatHadATurn(path);

        Assert.NotNull(new SessionStore(path).Get(1));
    }

    [Fact]
    public async Task Deliver_AfterARestart_LoadsTheThreadsSavedHarnessSession()
    {
        var path = AStorePath();
        await ARunnerThatHadATurn(path);
        var saved = new SessionStore(path).Get(1);

        var sink = await ARestartedRunnersTurn(path);

        Assert.Contains("LOADED:" + saved, sink.Said(1));
    }

    [Fact]
    public async Task Deliver_AfterARestart_DoesNotShowTheReplayedConversationAgain()
    {
        var path = AStorePath();
        await ARunnerThatHadATurn(path);

        var sink = await ARestartedRunnersTurn(path);

        Assert.Single(sink.Events, e => e.Kind == StreamKinds.Text);     // the harness's REPLAYED chunk was dropped
    }

    [Fact]
    public async Task Deliver_AfterARestart_LeavesTheInstructionsOut()
    {
        var path = AStorePath();
        await ARunnerThatHadATurn(path);

        var sink = await ARestartedRunnersTurn(path);

        Assert.DoesNotContain("Be brief.", sink.Said(1));                // it's the same harness session: no instructions again
    }

    [Fact]
    public async Task Deliver_AfterARestart_KeepsTheSameSavedHarnessSession()
    {
        var path = AStorePath();
        await ARunnerThatHadATurn(path);
        var saved = new SessionStore(path).Get(1);

        await ARestartedRunnersTurn(path);

        Assert.Equal(saved, new SessionStore(path).Get(1));
    }

    [Fact]
    public async Task Deliver_WhenTheSavedHarnessSessionWillNotLoad_StartsANewOne()
    {
        var path = AStorePath();
        new SessionStore(path).Set(1, "bad-session");

        var sink = await ARestartedRunnersTurn(path);

        var text = Assert.Single(sink.Events, e => e.Kind == StreamKinds.Text).Text!;
        Assert.Contains("Be brief.", text);
        Assert.DoesNotContain("LOADED", text);
    }

    [Fact]
    public async Task Deliver_WhenTheSavedHarnessSessionWillNotLoad_SavesTheNewOne()
    {
        var path = AStorePath();
        new SessionStore(path).Set(1, "bad-session");

        await ARestartedRunnersTurn(path);

        Assert.NotEqual("bad-session", new SessionStore(path).Get(1));
    }
}
