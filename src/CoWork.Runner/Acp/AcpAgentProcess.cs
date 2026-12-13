using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CoWork.Runner.Acp;

/// <summary>A harness running as a child process in its own process group, with an <see cref="AcpClient"/> on its stdio, and a
/// <see cref="HarnessMark"/> in its environment that everything it starts inherits. We only ever signal our own child's group (by pid) and
/// the processes that carry this harness's mark, never by name.</summary>
public sealed class AcpAgentProcess : IAsyncDisposable
{
    [DllImport("libc", SetLastError = true)] private static extern int kill(int pid, int sig);

    private readonly Process _process;
    private readonly bool _ownGroup;
    private readonly HarnessMark _mark;
    private readonly StringBuilder _stderr = new();
    public AcpClient Client { get; }
    public bool IsRunning => !_process.HasExited;
    public int ProcessId => _process.Id;

    public string Stderr { get { lock (_stderr) return _stderr.ToString().Trim(); } }

    private AcpAgentProcess(Process p, bool ownGroup, HarnessMark mark, AcpClient client) { _process = p; _ownGroup = ownGroup; _mark = mark; Client = client; }

    public static AcpAgentProcess Start(string[] command, string workingDirectory, IReadOnlyDictionary<string, string>? env = null)
    {
        var args = command.ToList();
        // `setsid` makes the harness a process group leader (pgid == pid) on Linux, so we can stop it and its children together.
        var useSetsid = OperatingSystem.IsLinux() && File.Exists("/usr/bin/setsid");
        if (useSetsid) args.Insert(0, "/usr/bin/setsid");
        var psi = new ProcessStartInfo
        {
            FileName = args[0], WorkingDirectory = workingDirectory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var a in args.Skip(1)) psi.ArgumentList.Add(a);
        if (env is not null) foreach (var (k, v) in env) psi.Environment[k] = v;
        var mark = new HarnessMark();
        psi.Environment[HarnessMark.Variable] = mark.Value;
        var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start " + command[0]);
        var client = new AcpClient(p.StandardOutput, p.StandardInput);
        var agent = new AcpAgentProcess(p, useSetsid, mark, client);
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            lock (agent._stderr) { agent._stderr.AppendLine(e.Data); if (agent._stderr.Length > 8192) agent._stderr.Remove(0, agent._stderr.Length - 8192); }
        };
        p.BeginErrorReadLine();
        client.Closed += e => { if (e is not null) lock (agent._stderr) agent._stderr.AppendLine("reader stopped: " + e); };
        client.Start();
        return agent;
    }

    /// <summary>How long a harness, and then everything it started, gets to end on its own before it is made to.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private const int SIGTERM = 15, SIGKILL = 9;

    /// <summary>Stops the harness and everything it started. Most harnesses exit when their input ends, but the programs they
    /// started (a dev server, a watcher) don't. Some stay in the harness's process group after it has gone: that group is ours
    /// whether its leader has exited or not (Linux never hands out a pid while a group still uses it as its id). Others left it
    /// (OpenCode starts each shell command in a session of its own; setsid, a double fork) but still carry the harness's mark. Both
    /// get SIGTERM, then SIGKILL for whatever is still there after the grace period. Without setsid, the harness's process tree
    /// is killed if the harness hasn't exited by then.</summary>
    public async ValueTask DisposeAsync()
    {
        try { _process.StandardInput.Close(); } catch { }
        await Until(() => _process.HasExited, Grace);
        if (!_ownGroup && !_process.HasExited)
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
            await Until(() => _process.HasExited, Grace);
        }
        await EndEverythingItStarted();
        await Client.DisposeAsync();
    }

    private async Task EndEverythingItStarted()
    {
        var group = -_process.Id;
        bool GroupIsGone() => !_ownGroup || kill(group, 0) != 0;
        bool AllGone() => GroupIsGone() && _mark.Carriers().Count == 0;
        int Signal(int signal) => (_ownGroup && kill(group, signal) == 0 ? 1 : 0) + _mark.Signal(signal);

        if (Signal(SIGTERM) == 0) return;                            // nothing left
        if (await Until(AllGone, Grace)) return;
        // SIGKILL until all are gone: a program that forked while it was being ended has a child that wasn't signalled yet
        await Until(() => Signal(SIGKILL) == 0, Grace);
    }

    /// <summary>Waits until <paramref name="done"/>, checking every 25 ms; false if it still isn't after <paramref name="limit"/>.
    /// (Process.WaitForExitAsync isn't enough: it also waits for stderr to close, which a program the harness started may keep open.)</summary>
    private static async Task<bool> Until(Func<bool> done, TimeSpan limit)
    {
        var until = DateTime.UtcNow + limit;
        while (!done())
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(25);
        }
        return true;
    }
}
