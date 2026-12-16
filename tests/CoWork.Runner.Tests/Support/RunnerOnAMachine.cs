using CoWork.Contracts;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Support;

/// <summary>A runner on a person's machine, in a scratch folder of its own: the agent's folder on the runner (<see cref="AgentRoot"/>), an
/// invented checkout-app repository, and project folders. Real git, the fake harness.</summary>
public sealed class RunnerOnAMachine : IDisposable
{
    public RunnerOnAMachine() { Directory.CreateDirectory(Dir); }
    public void Dispose() { try { Directory.Delete(Dir, recursive: true); } catch { } }

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), $"cowork-ws-{Guid.NewGuid():N}");
    /// <summary>The agent's own folder on the runner: clones, worktrees and per-project harness data live under it.</summary>
    public string AgentRoot => Path.Combine(Dir, "runner", "srv-1");
    /// <summary>Where Alex works on checkout-app before pushing to its bare repository.</summary>
    public string Seed => Path.Combine(Dir, "seed");
    public string SessionStorePath => Path.Combine(Dir, "sessions.json");

    /// <summary>An adapter for the agent, with its folder on this machine.</summary>
    public AcpAdapter AnAdapter(RecordingSink sink, SessionStore? store = null) => new(sink, store, AgentRoot);

    /// <summary>An invented checkout-app: a bare repository with README.md and src/tax.ts on main.</summary>
    public string ACheckoutAppRepository()
    {
        Directory.CreateDirectory(Path.Combine(Seed, "src"));
        Git.Run(Seed, "init", "-q", "-b", "main");
        File.WriteAllText(Path.Combine(Seed, "README.md"), "# checkout-app\n");
        File.WriteAllText(Path.Combine(Seed, "src", "tax.ts"), "export const roundTax = (n: number) => Math.round(n * 100) / 100\n");
        Git.Run(Seed, "add", "."); Git.Run(Seed, "commit", "-q", "-m", "Cart and tax");
        var bare = Path.Combine(Dir, "checkout-app.git");
        Git.Run(Dir, "clone", "-q", "--bare", Seed, bare);
        return bare;
    }

    /// <summary>Someone pushes a CHANGELOG.md to checkout-app's main.</summary>
    public void SomeonePushesToMain(string bare)
    {
        File.WriteAllText(Path.Combine(Seed, "CHANGELOG.md"), "Rounding fixed\n");
        Git.Run(Seed, "add", "."); Git.Run(Seed, "commit", "-q", "-m", "Changelog"); Git.Run(Seed, "push", "-q", bare, "main");
    }

    /// <summary>An agent pushed <paramref name="branch"/> to checkout-app, with NOTES.md on it (a thread's branch, pushed through CoWork).</summary>
    public void SomeonePushesABranch(string bare, string branch)
    {
        Git.Run(Seed, "checkout", "-q", "-b", branch);
        File.WriteAllText(Path.Combine(Seed, "NOTES.md"), "Rounds the total, not each line\n");
        Git.Run(Seed, "add", "."); Git.Run(Seed, "commit", "-q", "-m", "Notes"); Git.Run(Seed, "push", "-q", bare, branch);
        Git.Run(Seed, "checkout", "-q", "main");
    }

    /// <summary>A person's own git checkout, a project folder on branch trunk with spec.md.</summary>
    public string AGitFolder()
    {
        var folder = Path.Combine(Dir, "specs"); Directory.CreateDirectory(folder);
        Git.Run(folder, "init", "-q", "-b", "trunk"); File.WriteAllText(Path.Combine(folder, "spec.md"), "refunds\n");
        Git.Run(folder, "add", "."); Git.Run(folder, "commit", "-q", "-m", "Spec");
        return folder;
    }

    /// <summary>A project folder that isn't a git checkout.</summary>
    public string APlainFolder()
    {
        var folder = Path.Combine(Dir, "data-folder"); Directory.CreateDirectory(folder);
        return folder;
    }

    public static DeliverMessage AMessage(long thread, string text, long? project, ThreadWorkspace? ws) =>
        new(thread * 10, thread, 1, "reviewer", "", FakeHarness.Command(), Path.GetTempPath(), text, false, project, ws);

    public static ThreadWorkspace OnTheRepository(string url, string branch) => new(3, "app", "repository", url, "main", null, branch);
    public static ThreadWorkspace OnTheFolder(string path, string branch) => new(4, "specs", "folder", null, null, path, branch);
    public static ThreadWorkspace OnThePlainFolder(string path, string branch) => new(5, "data", "folder", null, null, path, branch);
    public static ThreadWorkspace OnNoWorkspace(string branch) => new(null, "none", "none", null, null, null, branch);
}
