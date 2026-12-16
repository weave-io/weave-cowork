using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.FakeHarness;
using static CoWork.Runner.Tests.Support.RunnerOnAMachine;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A thread in a project works in its own workspace: a worktree on its own branch of a clone made once per agent and repository, a
/// worktree of a git folder, a plain folder as it is, or an empty folder. Outside a project, the agent works in its agent folder.
/// Real git, the fake harness.</summary>
public class WorkspaceTests : IDisposable
{
    readonly RunnerOnAMachine _machine = new();
    public void Dispose() => _machine.Dispose();

    /// <summary>Rosa's thread 11 and Sam's thread 12 on checkout-app, in project 7, delivered at the same time; each writes a file.</summary>
    async Task<(RecordingSink Sink, string Rosas, string Sams)> TwoThreadsSideBySide(string bare)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await Task.WhenAll(
            sink.Turn(adapter, AMessage(11, "WRITE:rosa.txt WHERE", 7, OnTheRepository(bare, "cowork/rounding-11"))),
            sink.Turn(adapter, AMessage(12, "WRITE:sam.txt WHERE", 7, OnTheRepository(bare, "cowork/cart-12"))));
        return (sink, Field(sink.Said(11), "cwd"), Field(sink.Said(12), "cwd"));
    }

    /// <summary>One thread on checkout-app; where it works.</summary>
    async Task<(RecordingSink Sink, string Cwd)> AThreadOnTheRepository(string bare)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(11, "WRITE:rosa.txt WHERE", 7, OnTheRepository(bare, "cowork/rounding-11")));
        return (sink, Field(sink.Said(11), "cwd"));
    }

    /// <summary>A thread that wrote rosa.txt in its worktree of checkout-app and committed it as the agent.</summary>
    async Task<string> AThreadThatCommittedANote(string bare)
    {
        var (_, cwd) = await AThreadOnTheRepository(bare);
        Git.Run(cwd, "add", "rosa.txt");
        Git.CommitAsTheAgent(cwd, "Notes");
        return cwd;
    }

    /// <summary>A thread in project 7 on a person's git folder; where it works.</summary>
    async Task<(RecordingSink Sink, string Cwd)> AThreadOnTheGitFolder(string folder)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "WRITE:a.txt WHERE", 7, OnTheFolder(folder, "cowork/specs-1")));
        return (sink, Field(sink.Said(1), "cwd"));
    }

    async Task<RecordingSink> AThreadOnThePlainFolder(string folder)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(2, "WRITE:b.txt WHERE", 7, OnThePlainFolder(folder, "cowork/data-2")));
        return sink;
    }

    async Task<RecordingSink> AThreadWithNoWorkspace()
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(3, "WHERE", 8, OnNoWorkspace("cowork/talk-3")));
        return sink;
    }

    /// <summary>A thread outside any project, in the agent folder <paramref name="agentFolder"/>.</summary>
    async Task<RecordingSink> AThreadOutsideAProject(string agentFolder)
    {
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "WHERE", null, null) with { Workspace = agentFolder });
        return sink;
    }

    // ---- a repository: a worktree per thread -------------------------------------------------------------------------------------------

    [Fact]
    public async Task TwoThreadsOnARepository_WorkInDifferentWorktrees()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (_, rosas, sams) = await TwoThreadsSideBySide(bare);

        Assert.NotEqual(rosas, sams);
    }

    [Fact]
    public async Task TwoThreadsOnARepository_KeepEachOthersFilesApart()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (_, rosas, sams) = await TwoThreadsSideBySide(bare);

        Assert.True(File.Exists(Path.Combine(rosas, "rosa.txt"))); Assert.False(File.Exists(Path.Combine(rosas, "sam.txt")));
        Assert.True(File.Exists(Path.Combine(sams, "sam.txt"))); Assert.False(File.Exists(Path.Combine(sams, "rosa.txt")));
    }

    [Fact]
    public async Task TwoThreadsOnARepository_WorkOnTheirOwnBranches()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (_, rosas, sams) = await TwoThreadsSideBySide(bare);

        Assert.Equal(("cowork/rounding-11", "cowork/cart-12"), (Git.CurrentBranch(rosas), Git.CurrentBranch(sams)));
    }

    [Fact]
    public async Task TwoThreadsOnARepository_ShareOneCloneForTheAgentAndTheRepository()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (_, rosas, sams) = await TwoThreadsSideBySide(bare);

        // one clone for the agent and repository; both threads' worktrees belong to it
        Assert.Single(Directory.GetDirectories(Path.Combine(_machine.AgentRoot, "repos")));
        Assert.Equal(Git.Run(rosas, "rev-parse", "--git-common-dir"), Git.Run(sams, "rev-parse", "--git-common-dir"));
    }

    [Fact]
    public async Task AThreadOnARepository_HasTheProjectsBranchCheckedOut()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (_, cwd) = await AThreadOnTheRepository(bare);

        Assert.True(File.Exists(Path.Combine(cwd, "src", "tax.ts")));
    }

    [Fact]
    public async Task AThreadOnARepository_TellsTheServerItWorksInAWorktreeOnItsBranch()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (sink, _) = await AThreadOnTheRepository(bare);

        var where = sink.Events.Single(e => e.Kind == StreamKinds.Workspace);
        Assert.Equal(("worktree", "cowork/rounding-11", 3L), (where.Status, where.Title, where.WorkspaceId!.Value));
    }

    [Fact]
    public async Task AThreadOnARepository_TellsTheServerItsWorktreeIsAmongTheAgentsClones()
    {
        var bare = _machine.ACheckoutAppRepository();

        var (sink, _) = await AThreadOnTheRepository(bare);

        Assert.StartsWith(Path.Combine(_machine.AgentRoot, "repos"), sink.Events.Single(e => e.Kind == StreamKinds.Workspace).Text);
    }

    [Fact]
    public async Task ANewThread_StartsFromTheProjectsBranchAsItIsNow()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "WHERE", 7, OnTheRepository(bare, "cowork/one-1")));
        _machine.SomeonePushesToMain(bare);          // after the clone

        await sink.Turn(adapter, AMessage(2, "WHERE", 7, OnTheRepository(bare, "cowork/two-2")));

        Assert.True(File.Exists(Path.Combine(Field(sink.Said(2), "cwd"), "CHANGELOG.md")));
    }

    [Fact]
    public async Task AThreadStartedBeforeAPushToTheProjectsBranch_KeepsTheBranchAsItWas()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(1, "WHERE", 7, OnTheRepository(bare, "cowork/one-1")));
        _machine.SomeonePushesToMain(bare);

        await sink.Turn(adapter, AMessage(2, "WHERE", 7, OnTheRepository(bare, "cowork/two-2")));

        Assert.False(File.Exists(Path.Combine(Field(sink.Said(1), "cwd"), "CHANGELOG.md")));
    }

    [Fact]
    public async Task AThreadOnABranchTheRepositoryHasAlready_StartsFromThatBranch()
    {
        var bare = _machine.ACheckoutAppRepository();
        _machine.SomeonePushesABranch(bare, "cowork/rounding-11");          // an archived thread's branch, which a new thread continues

        var (_, cwd) = await AThreadOnTheRepository(bare);

        Assert.True(File.Exists(Path.Combine(cwd, "NOTES.md")));
    }

    // the pre-push hook: the thread's own branch may be pushed; the project's branch may not

    [Fact]
    public async Task Push_FromAThreadToTheProjectsBranch_IsRefused()
    {
        var bare = _machine.ACheckoutAppRepository();
        var cwd = await AThreadThatCommittedANote(bare);

        var push = Git.Try(cwd, "push", "origin", "HEAD:main");

        Assert.NotEqual(0, push.Code);
        Assert.Contains("pushing to main isn't allowed", push.Err);
    }

    [Fact]
    public async Task Push_FromAThreadToTheProjectsBranch_LeavesTheBranchAsItWas()
    {
        var bare = _machine.ACheckoutAppRepository();
        var cwd = await AThreadThatCommittedANote(bare);

        Git.Try(cwd, "push", "origin", "HEAD:main");

        Assert.Equal("Cart and tax", Git.LastCommitOn(bare, "main"));
    }

    [Fact]
    public async Task Push_FromAThreadToItsOwnBranch_Succeeds()
    {
        var bare = _machine.ACheckoutAppRepository();
        var cwd = await AThreadThatCommittedANote(bare);

        var push = Git.Try(cwd, "push", "-q", "origin", "cowork/rounding-11");

        Assert.Equal(0, push.Code);
        Assert.Equal("Notes", Git.LastCommitOn(bare, "cowork/rounding-11"));
    }

    // a restarted runner: the same thread finds the same worktree, and its harness session is loaded there

    [Fact]
    public async Task ARestartedRunner_FindsTheThreadsWorktreeAgain()
    {
        var bare = _machine.ACheckoutAppRepository();
        var store = new SessionStore(_machine.SessionStorePath);
        var before = new RecordingSink();
        await using (var a = _machine.AnAdapter(before, store)) await before.Turn(a, AMessage(13, "WHERE", 7, OnTheRepository(bare, "cowork/later-13")));

        var after = new RecordingSink();
        await using (var a = _machine.AnAdapter(after, store)) await after.Turn(a, AMessage(13, "WHERE again", 7, OnTheRepository(bare, "cowork/later-13")));

        Assert.Equal(Field(before.Said(13), "cwd"), Field(after.LastSaid(13), "cwd"));
    }

    [Fact]
    public async Task ARestartedRunner_LoadsTheThreadsHarnessSessionInItsWorktree()
    {
        var bare = _machine.ACheckoutAppRepository();
        var store = new SessionStore(_machine.SessionStorePath);
        var before = new RecordingSink();
        await using (var a = _machine.AnAdapter(before, store)) await before.Turn(a, AMessage(13, "WHERE", 7, OnTheRepository(bare, "cowork/later-13")));

        var after = new RecordingSink();
        await using (var a = _machine.AnAdapter(after, store)) await after.Turn(a, AMessage(13, "WHERE again", 7, OnTheRepository(bare, "cowork/later-13")));

        Assert.Contains("LOADED", after.LastSaid(13));
    }

    // ---- a folder: a git folder gets a worktree, a plain folder is used as it is -------------------------------------------------------

    [Fact]
    public async Task AThreadOnAGitFolder_WorksInAWorktreeOnItsOwnBranch()
    {
        var folder = _machine.AGitFolder();

        var (_, cwd) = await AThreadOnTheGitFolder(folder);

        Assert.NotEqual(folder, cwd);
        Assert.Equal("cowork/specs-1", Git.CurrentBranch(cwd));
    }

    [Fact]
    public async Task AThreadOnAGitFolder_LeavesThePersonsOwnCheckoutUntouched()
    {
        var folder = _machine.AGitFolder();

        await AThreadOnTheGitFolder(folder);

        Assert.False(File.Exists(Path.Combine(folder, "a.txt")));
        Assert.Equal("trunk", Git.CurrentBranch(folder));
    }

    [Fact]
    public async Task AThreadOnAGitFolder_TellsTheServerItWorksInAWorktree()
    {
        var folder = _machine.AGitFolder();

        var (sink, _) = await AThreadOnTheGitFolder(folder);

        Assert.Equal("worktree", sink.Events.Single(e => e.Kind == StreamKinds.Workspace).Status);
    }

    [Fact]
    public async Task Push_FromAGitFoldersWorktreeToTheBranchItCameFrom_IsRefused()
    {
        var folder = _machine.AGitFolder();
        var (_, cwd) = await AThreadOnTheGitFolder(folder);
        Git.Run(cwd, "add", "a.txt"); Git.CommitAsTheAgent(cwd, "A note");

        var push = Git.Try(cwd, "push", folder, "HEAD:trunk");

        Assert.NotEqual(0, push.Code);
        Assert.Contains("pushing to trunk isn't allowed", push.Err);      // protected: the branch it came from
    }

    [Fact]
    public async Task AThreadOnAPlainFolder_WorksInTheFolderItself()
    {
        var folder = _machine.APlainFolder();

        var sink = await AThreadOnThePlainFolder(folder);

        Assert.Equal(folder, Field(sink.Said(2), "cwd"));
        Assert.True(File.Exists(Path.Combine(folder, "b.txt")));
    }

    [Fact]
    public async Task AThreadOnAPlainFolder_TellsTheServerItWorksInAFolder()
    {
        var folder = _machine.APlainFolder();

        var sink = await AThreadOnThePlainFolder(folder);

        Assert.Equal("folder", sink.Events.Single(e => e.Kind == StreamKinds.Workspace).Status);
    }

    // ---- no workspace: an empty folder of the thread's own ------------------------------------------------------------------------------

    [Fact]
    public async Task AThreadWithNoWorkspace_WorksInAnEmptyFolderOfItsOwn()
    {
        var sink = await AThreadWithNoWorkspace();

        Assert.Equal(Path.Combine(_machine.AgentRoot, "projects", "8", "threads", "talk-3"), Field(sink.Said(3), "cwd"));
    }

    [Fact]
    public async Task AThreadWithNoWorkspace_TellsTheServerItWorksInAScratchFolder()
    {
        var sink = await AThreadWithNoWorkspace();

        Assert.Equal("scratch", sink.Events.Single(e => e.Kind == StreamKinds.Workspace).Status);
    }

    // ---- outside a project: the agent folder, as before ---------------------------------------------------------------------------------

    [Fact]
    public async Task AThreadOutsideAProject_WorksInTheAgentFolder()
    {
        var agentFolder = Path.Combine(_machine.Dir, "own");

        var sink = await AThreadOutsideAProject(agentFolder);

        Assert.Equal(agentFolder, Field(sink.Said(1), "cwd"));
    }

    [Fact]
    public async Task AThreadOutsideAProject_TellsTheServerNoWorkspace()
    {
        var sink = await AThreadOutsideAProject(Path.Combine(_machine.Dir, "own"));

        Assert.DoesNotContain(sink.Events, e => e.Kind == StreamKinds.Workspace);
    }

    [Fact]
    public async Task AThreadOutsideAProject_KeepsItsHarnessDataWhereItAlwaysWas()
    {
        var sink = await AThreadOutsideAProject(Path.Combine(_machine.Dir, "own"));

        Assert.Equal(TheRunnersOwnDataHome(), Field(sink.Said(1), "data"));
    }
}
