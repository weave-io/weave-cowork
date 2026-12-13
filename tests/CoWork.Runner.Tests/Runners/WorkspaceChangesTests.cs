using CoWork.Contracts;
using CoWork.Runner.Tests.Support;
using static CoWork.Runner.Tests.Support.FakeHarness;
using static CoWork.Runner.Tests.Support.RunnerOnAMachine;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The Workspace view's changes (the Changes canvas): what changed in a thread's worktree since its branch left the project's branch,
/// committed or not, new files included, ignored ones not; the workspace itself is left as it was. Real git, the fake harness.</summary>
public class WorkspaceChangesTests : IDisposable
{
    readonly RunnerOnAMachine _machine = new();
    public void Dispose() => _machine.Dispose();

    /// <summary>Rosa's thread 11 on checkout-app (project 7), whose agent wrote rosa.txt in its worktree on cowork/rounding-11.</summary>
    async Task<(string Bare, string Cwd)> RosasThreadWroteANote()
    {
        var bare = _machine.ACheckoutAppRepository();
        var sink = new RecordingSink();
        await using var adapter = _machine.AnAdapter(sink);
        await sink.Turn(adapter, AMessage(11, "WRITE:rosa.txt WHERE", 7, OnTheRepository(bare, "cowork/rounding-11")));
        return (bare, Field(sink.Said(11), "cwd"));
    }

    static Task<WorkspaceChanges> Changes(string cwd) => WorkspaceChangesReader.Read(cwd, "main");

    [Fact]
    public async Task Read_ANewFileNotAddedYet_IsListedAsAdded()
    {
        var (_, cwd) = await RosasThreadWroteANote();

        var c = await Changes(cwd);

        Assert.Equal(("rosa.txt", "added"), (Assert.Single(c.Files).Path, c.Files[0].Status));
    }

    [Fact]
    public async Task Read_ComparesTheThreadsBranchWithTheProjectsBranch()
    {
        var (_, cwd) = await RosasThreadWroteANote();

        var c = await Changes(cwd);

        Assert.Equal(("cowork/rounding-11", "main"), (c.Branch, c.Base));
    }

    [Fact]
    public async Task Read_ACommittedChange_IsListedWithItsCounts()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        File.AppendAllText(Path.Combine(cwd, "src", "tax.ts"), "export const levy = true\n");
        Git.Run(cwd, "add", "src/tax.ts");
        Git.CommitAsTheAgent(cwd, "Levy flag");

        var tax = (await Changes(cwd)).Files.Single(f => f.Path == "src/tax.ts");

        Assert.Equal(("modified", 1, 0), (tax.Status, tax.Added, tax.Removed));
    }

    [Fact]
    public async Task Read_AnEditNotCommittedYet_HasItsHunks()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        File.WriteAllText(Path.Combine(cwd, "src", "tax.ts"), "export const roundTax = (n: number) => Math.round(n * 1000) / 1000\n");

        var tax = (await Changes(cwd)).Files.Single(f => f.Path == "src/tax.ts");

        Assert.Equal("@@ -1 +1 @@\n-export const roundTax = (n: number) => Math.round(n * 100) / 100\n+export const roundTax = (n: number) => Math.round(n * 1000) / 1000", tax.Patch);
    }

    [Fact]
    public async Task Read_ADeletedFile_IsListedAsDeleted()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        File.Delete(Path.Combine(cwd, "README.md"));

        var readme = (await Changes(cwd)).Files.Single(f => f.Path == "README.md");

        Assert.Equal(("deleted", 0, 1), (readme.Status, readme.Added, readme.Removed));
    }

    [Fact]
    public async Task Read_AFileGitIgnores_IsLeftOut()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        File.WriteAllText(Path.Combine(cwd, ".gitignore"), "*.log\n");
        File.WriteAllText(Path.Combine(cwd, "dev-server.log"), "listening on 5173\n");

        var paths = (await Changes(cwd)).Files.Select(f => f.Path);

        Assert.Equal([".gitignore", "rosa.txt"], paths);
    }

    [Fact]
    public async Task Read_LeavesTheWorkspacesOwnIndexAsItWas()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        var before = Git.Run(cwd, "status", "--porcelain");

        await Changes(cwd);

        Assert.Equal(before, Git.Run(cwd, "status", "--porcelain"));
    }

    [Fact]
    public async Task Read_AfterTheProjectsBranchMovedOn_LeavesOutWhatOthersPushedThere()
    {
        var (bare, cwd) = await RosasThreadWroteANote();
        _machine.SomeonePushesToMain(bare);
        Git.Run(cwd, "fetch", "-q", "origin");

        var paths = (await Changes(cwd)).Files.Select(f => f.Path);

        Assert.Equal(["rosa.txt"], paths);
    }

    [Fact]
    public async Task Read_AFileWithMoreChangesThanTheCanvasShows_IsCutAtWholeLines()
    {
        var (_, cwd) = await RosasThreadWroteANote();
        File.WriteAllLines(Path.Combine(cwd, "big.txt"), Enumerable.Range(0, 20_000).Select(i => $"line {i} of the price list"));

        var big = (await Changes(cwd)).Files.Single(f => f.Path == "big.txt");

        Assert.True(big.PatchCut && big.Patch!.Length <= WorkspaceView.MaxPatchBytes && big.Patch.EndsWith("of the price list"), $"{big.Patch?.Length} bytes");
    }

    [Fact]
    public async Task Read_AFolderThatIsntGit_SaysThereIsNoBranchToCompare()
    {
        var c = await WorkspaceChangesReader.Read(_machine.APlainFolder(), "main");

        Assert.Equal("The workspace isn't a git repository, so there's no branch to compare.", c.Problem);
    }

    [Fact]
    public async Task Find_AfterTheRunnerRestarted_FindsTheThreadsWorktreeWithoutADelivery()
    {
        var (bare, cwd) = await RosasThreadWroteANote();

        var found = await new Workspaces(_machine.AgentRoot).Find(7, OnTheRepository(bare, "cowork/rounding-11"), null);

        Assert.Equal(cwd, found);
    }

    [Fact]
    public async Task Find_AThreadThatHasNoWorkspaceYet_MakesNone()
    {
        var bare = _machine.ACheckoutAppRepository();

        var found = await new Workspaces(_machine.AgentRoot).Find(7, OnTheRepository(bare, "cowork/cart-12"), null);

        Assert.Null(found);
    }
}
