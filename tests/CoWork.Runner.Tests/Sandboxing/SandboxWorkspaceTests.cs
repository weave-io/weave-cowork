using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>The runner inside a sandbox: every message works in the one workspace the pool made. Podman itself is checked by the live check.</summary>
public class SandboxWorkspaceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-sb-{Guid.NewGuid():N}");
    public SandboxWorkspaceTests() { Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { } }

    string TheSandboxsWorkspace => Path.Combine(_dir, "work", "repo");

    /// <summary>A sandbox for thread 42 whose pool made a git workspace on branch cowork/compare-tax-apis-42; a turn that asks WHERE.</summary>
    async Task<RecordingSink> ATurnInASandbox()
    {
        Directory.CreateDirectory(TheSandboxsWorkspace);
        Git.Run(TheSandboxsWorkspace, "init", "-q", "-b", "cowork/compare-tax-apis-42");
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, new SessionStore(Path.Combine(_dir, "sessions.json")), Path.Combine(_dir, "runner"), sandboxWorkspace: TheSandboxsWorkspace);
        var ws = new ThreadWorkspace(3, "app", "repository", "/srv/git/checkout-app.git", "main", null, "cowork/compare-tax-apis-42");
        await sink.Turn(adapter, new DeliverMessage(1, 42, 7, "researcher", "", FakeHarness.Command(), "", "WHERE", false, 9, ws));
        return sink;
    }

    [Fact]
    public async Task Deliver_InASandbox_TellsTheServerItWorksInTheSandboxsWorkspace()
    {
        var sink = await ATurnInASandbox();

        var where = sink.Events.Single(e => e.Kind == StreamKinds.Workspace);
        Assert.Equal(("sandbox", "cowork/compare-tax-apis-42", TheSandboxsWorkspace), (where.Status, where.Title, where.Text));
    }

    [Fact]
    public async Task Deliver_InASandbox_StartsTheHarnessSessionInTheSandboxsWorkspace()
    {
        var sink = await ATurnInASandbox();

        Assert.Contains($"cwd={TheSandboxsWorkspace}", sink.Said(42));
    }

    [Fact]
    public async Task Deliver_InASandbox_KeepsNoDataFolderPerProject()
    {
        var sink = await ATurnInASandbox();

        Assert.DoesNotContain("/projects/9/", sink.Said(42));          // no per-project data folder: the sandbox is the thread's own
    }

    [Fact]
    public async Task Deliver_InASandbox_MakesNoWorktree()
    {
        await ATurnInASandbox();

        Assert.False(Directory.Exists(Path.Combine(_dir, "runner", "worktrees")));
    }
}
