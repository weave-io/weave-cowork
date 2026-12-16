using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.FakeHarness;
using static CoWork.Runner.Tests.Support.RunnerOnAMachine;

namespace CoWork.Runner.Tests.Runners;

/// <summary>EndThread (thread archive, slice 6): the thread is archived, so a personal agent's runner ends its harness session, forgets it, and
/// removes its worktree, keeping the branch when it has commits not on its base and the whole worktree when it has changes not committed (as a
/// sandbox's volume is kept). It leaves a harness process alone while other threads use it. Real git, the fake harness.</summary>
public class EndingAThreadTests : IDisposable
{
    readonly RunnerOnAMachine _machine = new();
    public void Dispose() => _machine.Dispose();

    static readonly ThreadWorkspace Rounding = OnTheRepository("", "cowork/rounding-11");
    static ThreadWorkspace RosasThreadOn(string bare) => OnTheRepository(bare, "cowork/rounding-11");
    static EndThread EndOf(long thread, long? project, ThreadWorkspace? ws) => new(thread, project, ws, null, "main");

    /// <summary>The clone checkout-app's worktrees belong to, and whether a branch is in it.</summary>
    string TheClone() => Directory.GetDirectories(Path.Combine(_machine.AgentRoot, "repos")).Single();
    bool TheCloneHasBranch(string branch) => Git.Try(TheClone(), "rev-parse", "--verify", "--quiet", "refs/heads/" + branch).Code == 0;

    /// <summary>Rosa's thread 11 on checkout-app in project 7, where the agent wrote rosa.txt (not added); its worktree.</summary>
    async Task<string> RosasThreadWorked(AcpAdapter adapter, RecordingSink sink, string bare)
    {
        await sink.Turn(adapter, AMessage(11, "WRITE:rosa.txt WHERE", 7, RosasThreadOn(bare)));
        return Field(sink.Said(11), "cwd");
    }

    // ---- the worktree ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task EndThread_OfAThreadWithNoChangesOnItsBranch_RemovesItsWorktree()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((ThreadEnd.Removed, false), (ended.Worktree, Directory.Exists(cwd)));
    }

    [Fact]
    public async Task EndThread_OfAThreadWithNoChangesOnItsBranch_DeletesTheBranch()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await RosasThreadWorked(adapter, sink, bare);

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal(("cowork/rounding-11", false, false), (ended.Branch, ended.BranchKept, TheCloneHasBranch("cowork/rounding-11")));
    }

    [Fact]
    public async Task EndThread_OfAThreadThatCommitted_RemovesItsWorktreeAndKeepsItsBranch()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);
        Git.Run(cwd, "add", "rosa.txt"); Git.CommitAsTheAgent(cwd, "Notes");

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((ThreadEnd.Removed, false, true, true), (ended.Worktree, Directory.Exists(cwd), ended.BranchKept, TheCloneHasBranch("cowork/rounding-11")));
    }

    [Fact]
    public async Task EndThread_OfAThreadThatCommitted_SaysWhyTheBranchIsKept()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);
        Git.Run(cwd, "add", "rosa.txt"); Git.CommitAsTheAgent(cwd, "Notes");

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal("cowork/rounding-11 has 1 commit not on main, so the branch is kept", ended.Reason);
    }

    [Fact]
    public async Task EndThread_OfAThreadWithChangesNotCommitted_KeepsTheWholeWorktree()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);
        File.AppendAllText(Path.Combine(cwd, "src", "tax.ts"), "// rounds the total\n");

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((ThreadEnd.Kept, true, true), (ended.Worktree, File.Exists(Path.Combine(cwd, "src", "tax.ts")), ended.BranchKept));
        Assert.Equal("cowork/rounding-11 has 1 changed file not committed, so its worktree is kept", ended.Reason);
    }

    [Fact]
    public async Task EndThread_AfterARestart_FindsTheThreadsWorktreeAgainAndRemovesIt()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        string cwd;
        await using (var before = _machine.AnAdapter(sink)) cwd = await RosasThreadWorked(before, sink, bare);
        await using var restarted = _machine.AnAdapter(new RecordingSink());

        var ended = await restarted.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((ThreadEnd.Removed, false), (ended.Worktree, Directory.Exists(cwd)));
    }

    [Fact]
    public async Task EndThread_OfAThreadWhoseWorktreeIsGoneAlready_SaysThereWasNone()
    {
        _machine.ACheckoutAppRepository();
        await using var adapter = _machine.AnAdapter(new RecordingSink());

        var ended = await adapter.EndThread(EndOf(11, 7, Rounding));

        Assert.Equal(ThreadEnd.None, ended.Worktree);
    }

    [Fact]
    public async Task EndThread_OfAThreadOnAPersonsGitFolder_RemovesItsWorktreeAndLeavesTheirCheckoutAsItWas()
    {
        var folder = _machine.AGitFolder();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "WRITE:a.txt WHERE", 7, OnTheFolder(folder, "cowork/specs-1")));
        var cwd = Field(sink.Said(1), "cwd");

        var ended = await adapter.EndThread(EndOf(1, 7, OnTheFolder(folder, "cowork/specs-1")) with { BaseBranch = null });

        Assert.Equal((ThreadEnd.Removed, false, false), (ended.Worktree, Directory.Exists(cwd), ended.BranchKept));
        Assert.Equal(("trunk", "refunds\n"), (Git.CurrentBranch(folder), File.ReadAllText(Path.Combine(folder, "spec.md"))));
    }

    [Fact]
    public async Task EndThread_OfAThreadOnAPlainFolder_LeavesTheFolder()
    {
        var folder = _machine.APlainFolder();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(2, "WRITE:b.txt WHERE", 7, OnThePlainFolder(folder, "cowork/data-2")));

        var ended = await adapter.EndThread(EndOf(2, 7, OnThePlainFolder(folder, "cowork/data-2")));

        Assert.Equal((ThreadEnd.None, true), (ended.Worktree, File.Exists(Path.Combine(folder, "b.txt"))));
    }

    [Fact]
    public async Task EndThread_OfAThreadWithNoWorkspace_RemovesItsOwnFolder()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(3, "WRITE:c.txt WHERE", 8, OnNoWorkspace("cowork/talk-3")));
        var cwd = Field(sink.Said(3), "cwd");

        var ended = await adapter.EndThread(EndOf(3, 8, OnNoWorkspace("cowork/talk-3")));

        Assert.Equal((ThreadEnd.Removed, false), (ended.Worktree, Directory.Exists(cwd)));
    }

    [Fact]
    public async Task EndThread_OfAThreadOutsideAProject_LeavesTheAgentFolder()
    {
        var agentFolder = Path.Combine(_machine.Dir, "reviewer-folder");
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(4, "WRITE:d.txt", null, null) with { Workspace = agentFolder });

        var ended = await adapter.EndThread(new EndThread(4, null, null, agentFolder));

        Assert.Equal((ThreadEnd.None, true), (ended.Worktree, File.Exists(Path.Combine(agentFolder, "d.txt"))));
    }

    // ---- a thread that continues it (Continue in a new thread works on the archived thread's branch) ----------------------------------

    /// <summary>Thread 21 continues Rosa's thread 11: the same branch, so the same worktree.</summary>
    static DeliverMessage TheThreadThatContinuesIt(string bare) => AMessage(21, "WHERE", 7, RosasThreadOn(bare));

    [Fact]
    public async Task EndThread_ArrivingAfterAThreadThatContinuesItStartedWorking_LeavesTheWorktreeItWorksIn()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);
        await sink.Turn(adapter, TheThreadThatContinuesIt(bare));

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((ThreadEnd.Kept, true, true), (ended.Worktree, File.Exists(Path.Combine(cwd, "rosa.txt")), TheCloneHasBranch("cowork/rounding-11")));
        Assert.Equal("another thread works in it, so its worktree is kept", ended.Reason);
    }

    [Fact]
    public async Task EndThread_ArrivingAfterAThreadThatContinuesItStartedWorking_StillEndsItsOwnHarnessSession()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        var store = new SessionStore(_machine.SessionStorePath);
        await using var adapter = _machine.AnAdapter(sink, store);
        await RosasThreadWorked(adapter, sink, bare);
        await sink.Turn(adapter, TheThreadThatContinuesIt(bare));

        await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Equal((null, true), (store.Get(11), store.Get(21) is not null));
    }

    [Fact]
    public async Task EndThread_WithKeepWorkspace_EndsTheHarnessSessionAndLeavesTheWorktree()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        var store = new SessionStore(_machine.SessionStorePath);
        await using var adapter = _machine.AnAdapter(sink, store);
        var cwd = await RosasThreadWorked(adapter, sink, bare);

        var ended = await adapter.EndThread(TheServersEndThreadForAThreadSomeoneContinued(11, 7));

        Assert.Equal((ThreadEnd.Kept, true, true, (string?)null), (ended.Worktree, Directory.Exists(cwd), TheCloneHasBranch("cowork/rounding-11"), store.Get(11)));
        Assert.Equal("a thread that continues it works there, so its worktree is kept", ended.Reason);
    }

    [Fact]
    public async Task EndThread_WithKeepWorkspace_SaysTheBranchStays()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await RosasThreadWorked(adapter, sink, bare);

        var ended = await adapter.EndThread(TheServersEndThreadForAThreadSomeoneContinued(11, 7));

        Assert.True(ended.BranchKept);
    }

    /// <summary>EndThread as the server sends it for a thread someone continued: KeepWorkspace, and no workspace.</summary>
    static EndThread TheServersEndThreadForAThreadSomeoneContinued(long thread, long project) => EndOf(thread, project, null) with { KeepWorkspace = true };

    [Fact]
    public async Task EndThread_ForAThreadSomeoneContinued_ReachingARunnerFromBeforeKeepWorkspace_LeavesTheWorktree()
    {
        // a runner from between EndThread (#246) and KeepWorkspace (#253) ignored KeepWorkspace, had no guard for another live harness session,
        // and ended a thread with Workspaces.End(project, the message's workspace, base branch)
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var cwd = await RosasThreadWorked(adapter, sink, bare);
        var end = TheServersEndThreadForAThreadSomeoneContinued(11, 7);

        var ended = await new Workspaces(_machine.AgentRoot).End(end.ProjectId, end.ThreadWorkspace, end.BaseBranch);

        Assert.Equal((ThreadEnd.None, true, true), (ended.Worktree, File.Exists(Path.Combine(cwd, "rosa.txt")), TheCloneHasBranch("cowork/rounding-11")));
    }

    // ---- the harness session -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task EndThread_ClosesTheThreadsHarnessSession()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        var store = new SessionStore(_machine.SessionStorePath);
        await using var adapter = _machine.AnAdapter(sink, store);
        await sink.Turn(adapter, AMessage(12, "ECHO cart", 7, OnTheRepository(bare, "cowork/cart-12")));
        await RosasThreadWorked(adapter, sink, bare);
        var rosas = store.Get(11);

        await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));
        await sink.Turn(adapter, AMessage(12, "CLOSED", 7, OnTheRepository(bare, "cowork/cart-12")));

        Assert.Equal($"CLOSED[{rosas}]", sink.LastSaid(12));
    }

    [Fact]
    public async Task EndThread_ForgetsTheHarnessSessionInTheSessionStore()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        var store = new SessionStore(_machine.SessionStorePath);
        await using var adapter = _machine.AnAdapter(sink, store);
        await RosasThreadWorked(adapter, sink, bare);

        await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.Null(new SessionStore(_machine.SessionStorePath).Get(11));
    }

    [Fact]
    public async Task EndThread_WithAHarnessThatCannotCloseSessions_StillEndsTheThread()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        var store = new SessionStore(_machine.SessionStorePath);
        await using var adapter = _machine.AnAdapter(sink, store);
        await sink.Turn(adapter, AMessage(11, "WHERE", 7, RosasThreadOn(bare)) with { HarnessCommand = ["env", "FAKE_NO_CLOSE=1", .. Command()] });

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare))).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal((ThreadEnd.Removed, (string?)null), (ended.Worktree, store.Get(11)));
    }

    [Fact]
    public async Task EndThread_WhileATurnRuns_StopsTheTurnFirst()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        var turn = adapter.Deliver(AMessage(11, "WAIT until stopped", 7, RosasThreadOn(bare)));
        await sink.Saw(11, "WORKING");

        var ended = await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));
        await turn;

        Assert.Equal((ThreadEnd.Removed, true), (ended.Worktree, sink.Said(11).EndsWith("STOPPED")));
    }

    [Fact]
    public async Task EndThread_WhileAnotherThreadUsesTheHarness_LeavesTheHarnessRunning()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(12, "WHERE", 7, OnTheRepository(bare, "cowork/cart-12")));
        await RosasThreadWorked(adapter, sink, bare);
        var before = Field(sink.Said(12), "pid");

        await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));
        await sink.Turn(adapter, AMessage(12, "WHERE", 7, OnTheRepository(bare, "cowork/cart-12")));

        Assert.Equal(before, Field(sink.LastSaid(12), "pid"));
    }

    [Fact]
    public async Task EndThread_OfTheLastThreadOnAHarness_StopsTheHarness()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(11, "WHERE", 7, RosasThreadOn(bare)));
        var pid = int.Parse(Field(sink.Said(11), "pid"));

        await adapter.EndThread(EndOf(11, 7, RosasThreadOn(bare)));

        Assert.True(HasExited(pid));
    }

    static bool HasExited(int pid)
    {
        try { using var p = System.Diagnostics.Process.GetProcessById(pid); return p.HasExited; }
        catch (ArgumentException) { return true; }
    }
}
