using System.Diagnostics;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>The pool's script that makes a new sandbox's copy of the repository (<see cref="PoolLink.PrepareRepository"/>), run here with sh and
/// git under a scratch root instead of in the preparing container. checkout-app's mirror has main; a thread works on cowork/fix-the-rounding-3.
/// Podman itself is checked by the live check (tests/live/thread-continue-kept-work.mjs).</summary>
public class SandboxVolumeTests : IDisposable
{
    const string Branch = "cowork/fix-the-rounding-3";
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-vol-{Guid.NewGuid():N}");
    string Root => Path.Combine(_dir, "pool");
    string Mirror => Path.Combine(Root, "mirror");
    string TheNewVolumesRepository => Path.Combine(Root, "work", "repo");
    string TheKeptVolumesRepository => Path.Combine(_dir, "kept", "repo");

    public SandboxVolumeTests()
    {
        var seed = Path.Combine(_dir, "seed");
        Directory.CreateDirectory(seed);
        Git.Run(seed, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(seed, "refunds.ts"), "// A refund rounds each line.\n");
        Git.Run(seed, "add", "."); Git.Run(seed, "commit", "-q", "-m", "Refunds");
        Directory.CreateDirectory(Root);
        Git.Run(_dir, "clone", "-q", "--mirror", seed, Mirror);
    }
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { } }

    /// <summary>The archived thread's volume, kept for a commit on its branch that was never pushed. Returns the commit.</summary>
    string AKeptVolumeWithACommitNeverPushed()
    {
        Git.Run(_dir, "clone", "-q", "--branch", "main", Mirror, TheKeptVolumesRepository);
        Git.Run(TheKeptVolumesRepository, "checkout", "-q", "-b", Branch);
        File.WriteAllText(Path.Combine(TheKeptVolumesRepository, "refunds.ts"), "// A refund rounds the order total once.\n");
        Git.Run(TheKeptVolumesRepository, "add", "."); Git.CommitAsTheAgent(TheKeptVolumesRepository, "Round refunds once");
        return Git.Run(TheKeptVolumesRepository, "rev-parse", "HEAD");
    }

    /// <summary>The repository has the branch (pushed), with a commit of its own on main, or on the kept volume's branch.</summary>
    string TheRepositoryHasTheBranch(bool onTheKeptBranch = false)
    {
        var push = Path.Combine(_dir, "push");
        Git.Run(_dir, "clone", "-q", Mirror, push);
        if (onTheKeptBranch) Git.Run(push, "fetch", "-q", TheKeptVolumesRepository, Branch);
        Git.Run(push, "checkout", "-q", "-b", Branch, onTheKeptBranch ? "FETCH_HEAD" : "origin/main");
        File.WriteAllText(Path.Combine(push, "notes.md"), "Pushed.\n");
        Git.Run(push, "add", "."); Git.CommitAsTheAgent(push, "Pushed note");
        Git.Run(push, "push", "-q", "origin", Branch);
        return Git.Run(push, "rev-parse", "HEAD");
    }

    /// <summary>Runs the script as the pool does, with <paramref name="kept"/> as $KEPT (none: a thread that continues nothing).</summary>
    void Prepare(string? kept = null)
    {
        var psi = new ProcessStartInfo("sh", new[] { "-c", PoolLink.PrepareRepository }) { RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var (k, v) in new[] { ("R", Root), ("BASE", "main"), ("BRANCH", Branch), ("URL", "/srv/git/checkout-app.git"), ("KEPT", kept ?? "") })
            psi.Environment[k] = v;
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException("the script failed: " + err);
    }

    string Head() => Git.Run(TheNewVolumesRepository, "rev-parse", "HEAD");

    [Fact]
    public void Prepare_ForAThreadThatContinuesNothing_StartsTheBranchFromTheProjectsBranch()
    {
        Prepare();

        Assert.Equal((Branch, Git.Run(_dir, "--git-dir", Mirror, "rev-parse", "main")), (Git.CurrentBranch(TheNewVolumesRepository), Head()));
    }

    [Fact]
    public void Prepare_WhenTheRepositoryHasTheBranch_StartsFromIt()
    {
        var pushed = TheRepositoryHasTheBranch();

        Prepare();

        Assert.Equal(pushed, Head());
    }

    [Fact]
    public void Prepare_ContinuingAThreadWhoseVolumeWasKept_StartsTheBranchFromTheKeptCommit()
    {
        var kept = AKeptVolumeWithACommitNeverPushed();

        Prepare(TheKeptVolumesRepository);

        Assert.Equal((Branch, kept), (Git.CurrentBranch(TheNewVolumesRepository), Head()));
    }

    [Fact]
    public void Prepare_ContinuingAThreadWhoseKeptBranchTheRepositoryHasAllOf_StartsFromTheRepositorys()
    {
        AKeptVolumeWithACommitNeverPushed();
        var pushed = TheRepositoryHasTheBranch(onTheKeptBranch: true);

        Prepare(TheKeptVolumesRepository);

        Assert.Equal(pushed, Head());
    }

    [Fact]
    public void Prepare_ContinuingAThreadWhoseKeptVolumeHasNoSuchBranch_StartsFromTheProjectsBranch()
    {
        Git.Run(_dir, "clone", "-q", "--branch", "main", Mirror, TheKeptVolumesRepository);

        Prepare(TheKeptVolumesRepository);

        Assert.Equal(Git.Run(_dir, "--git-dir", Mirror, "rev-parse", "main"), Head());
    }

    [Fact]
    public void Prepare_ContinuingAThreadWhoseVolumeWasKept_PointsOriginAtTheRealRepository()
    {
        AKeptVolumeWithACommitNeverPushed();

        Prepare(TheKeptVolumesRepository);

        Assert.Equal("/srv/git/checkout-app.git", Git.Run(TheNewVolumesRepository, "remote", "get-url", "origin"));
    }

    // ---- what keeps a volume when it's deleted ----

    [Fact]
    public void KeptBecause_ABranchWithACommit_KeepsTheVolume() =>
        Assert.Equal($"{Branch} has 1 commit not on main, so its volume is kept", PoolLink.KeptBecause(0, 1, Branch, "main", commitsCopied: false));

    [Fact]
    public void KeptBecause_CommitsCopiedIntoAContinuingThreadsVolume_DoNotKeepIt() =>
        Assert.Null(PoolLink.KeptBecause(0, 1, Branch, "main", commitsCopied: true));

    [Fact]
    public void KeptBecause_ChangesNotCommittedOnceTheCommitsWereCopied_StillKeepIt() =>
        Assert.Equal($"{Branch} has 2 changed files not committed, so its volume is kept", PoolLink.KeptBecause(2, 1, Branch, "main", commitsCopied: true));
}
