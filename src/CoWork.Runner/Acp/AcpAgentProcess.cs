using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace CoWork.Runner.Acp;

/// <summary>A harness running as a child process in its own process group, with an <see cref="AcpClient"/> on its stdio.
/// We only ever signal our own child's group (by pid), never by name.</summary>
public sealed class AcpAgentProcess : IAsyncDisposable
{
    [DllImport("libc", SetLastError = true)] private static extern int kill(int pid, int sig);

    private readonly Process _process;
    private readonly bool _ownGroup;
    private readonly StringBuilder _stderr = new();
    public AcpClient Client { get; }
    public bool IsRunning => !_process.HasExited;
    public int ProcessId => _process.Id;

    public string Stderr { get { lock (_stderr) return _stderr.ToString().Trim(); } }

    private AcpAgentProcess(Process p, bool ownGroup, AcpClient client) { _process = p; _ownGroup = ownGroup; Client = client; }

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
        var p = Process.Start(psi) ?? throw new InvalidOperationException("Couldn't start " + command[0]);
        var client = new AcpClient(p.StandardOutput, p.StandardInput);
        var agent = new AcpAgentProcess(p, useSetsid, client);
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

    /// <summary>How long a harness, and then its process group, gets to end on its own before it is made to.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private const int SIGTERM = 15, SIGKILL = 9;

    /// <summary>Stops the harness and everything it started. Most harnesses exit when their input ends, but the programs they
    /// started (a dev server, a watcher) don't: they stay in the harness's process group after it has gone. That group is ours
    /// whether its leader has exited or not (Linux never hands out a pid while a group still uses it as its id), so it always
    /// gets SIGTERM, then SIGKILL for whatever is still there after the grace period. Without setsid, the harness's process tree
    /// is killed if the harness hasn't exited by then.</summary>
    public async ValueTask DisposeAsync()
    {
        try { _process.StandardInput.Close(); } catch { }
        await Until(() => _process.HasExited, Grace);
        if (_ownGroup) await EndTheGroup();
        else if (!_process.HasExited)
        {
            try { _process.Kill(entireProcessTree: true); } catch { }
            await Until(() => _process.HasExited, Grace);
        }
        await Client.DisposeAsync();
    }

    private async Task EndTheGroup()
    {
        var group = -_process.Id;
        if (kill(group, SIGTERM) != 0) return;                       // nothing left in the group
        if (await Until(() => kill(group, 0) != 0, Grace)) return;
        kill(group, SIGKILL);
        await Until(() => kill(group, 0) != 0, Grace);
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
