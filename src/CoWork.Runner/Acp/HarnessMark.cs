using System.Runtime.InteropServices;
using System.Text;

namespace CoWork.Runner.Acp;

/// <summary>A mark the runner puts in a harness's environment, which every program the harness starts inherits, however it was started:
/// in a session of its own (OpenCode starts each shell command so), after a double fork, or with <c>nohup … &amp;</c> from a shell that has
/// since exited. Programs that left the harness's process group still carry it, so the runner finds them by it (Linux, through /proc) and
/// ends them with the harness. A program that clears its environment (<c>env -i</c>) drops the mark; one that stays in the harness's group
/// is still ended with the group.</summary>
internal sealed class HarnessMark
{
    public const string Variable = "COWORK_HARNESS_ID";

    [DllImport("libc", SetLastError = true)] private static extern uint getuid();
    [DllImport("libc", SetLastError = true)] private static extern int kill(int pid, int sig);
    [DllImport("libc", SetLastError = true)] private static extern int close(int fd);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)] private static extern int pidfd_open(long number, int pid, uint flags);
    [DllImport("libc", EntryPoint = "syscall", SetLastError = true)] private static extern int pidfd_send_signal(long number, int pidfd, int sig, IntPtr info, uint flags);
    private const long PidfdOpen = 434, PidfdSendSignal = 424;            // the same on every Linux architecture
    private const int ESRCH = 3;

    public string Value { get; } = Guid.NewGuid().ToString("N");
    private readonly byte[] _entry;

    public HarnessMark() => _entry = Encoding.ASCII.GetBytes($"{Variable}={Value}\0");

    /// <summary>Whether this runner can find programs by their mark here (it needs Linux's /proc).</summary>
    public static bool CanFind => OperatingSystem.IsLinux() && Directory.Exists("/proc/self");

    /// <summary>The processes, of this runner's own user, that carry the mark. A zombie has no environment left, so it doesn't count.</summary>
    public IReadOnlyList<int> Carriers()
    {
        var found = new List<int>();
        if (!CanFind) return found;
        var uid = getuid();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
            if (int.TryParse(Path.GetFileName(dir), out var pid) && pid != Environment.ProcessId && IsOurs(pid, uid) && Carries(pid))
                found.Add(pid);
        return found;
    }

    /// <summary>Sends <paramref name="signal"/> to every process that carries the mark; returns how many there were. Each one is checked
    /// for the mark again through a pidfd held while it is signalled, so a pid handed to some other program in between is never signalled.</summary>
    public int Signal(int signal)
    {
        var carriers = Carriers();
        foreach (var pid in carriers)
        {
            var fd = pidfd_open(PidfdOpen, pid, 0);
            if (fd < 0)
            {
                // ESRCH: it has gone. Anything else (a kernel older than 5.3, a sandbox without pidfds): plain kill, after checking again
                if (Marshal.GetLastPInvokeError() != ESRCH && Carries(pid)) kill(pid, signal);
                continue;
            }
            try { if (Carries(pid)) pidfd_send_signal(PidfdSendSignal, fd, signal, IntPtr.Zero, 0); }
            finally { close(fd); }
        }
        return carriers.Count;
    }

    /// <summary>Whether the process's real user is ours: /proc/&lt;pid&gt;/status is readable for every process, its environment only for ours.</summary>
    private static bool IsOurs(int pid, uint uid)
    {
        try
        {
            foreach (var line in File.ReadLines($"/proc/{pid}/status"))
                if (line.StartsWith("Uid:", StringComparison.Ordinal))
                    return line.Split('\t', StringSplitOptions.RemoveEmptyEntries) is [_, var real, ..] && real == uid.ToString();
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private bool Carries(int pid)
    {
        try
        {
            ReadOnlySpan<byte> environment = File.ReadAllBytes($"/proc/{pid}/environ");
            var at = environment.IndexOf(_entry);
            return at == 0 || (at > 0 && environment[at - 1] == 0);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
