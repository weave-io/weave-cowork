namespace CoWork.Runner.Tests.Support;

/// <summary>A program the fake harness started for its agent (its SERVE prompt), as an agent starts a dev server in its workspace: it
/// listens on a port, in a session of its own.</summary>
public sealed class ProgramTheAgentStarted : IDisposable
{
    static readonly TimeSpan Generous = TimeSpan.FromSeconds(20);

    readonly string _folder = Directory.CreateTempSubdirectory("cowork-program-").FullName;
    int _pid;

    /// <summary>Where the harness writes the program's pid and port once it listens.</summary>
    public string ReadyFile => Path.Combine(_folder, "program");

    /// <summary>The prompt that makes the fake harness start it.</summary>
    public string Prompt => "SERVE:" + ReadyFile;

    /// <summary>The program's pid, once the harness has started it.</summary>
    public int Pid => _pid != 0 ? _pid : _pid = int.Parse(File.ReadAllText(ReadyFile).Split(' ')[0]);

    /// <summary>Whether it still runs: /proc has it, it isn't a zombie, and its command line names this program's folder (so a reused
    /// pid doesn't count).</summary>
    public bool IsRunning => IsAlive(Pid, _folder);

    /// <summary>Waits until it has ended; false if it still runs after a generous wait.</summary>
    public Task<bool> Ends() => Until(() => !IsRunning);

    /// <summary>Waits until the harness with <paramref name="pid"/> has exited and been reaped.</summary>
    public static Task<bool> HarnessHasExited(string pid) => Until(() => !Directory.Exists($"/proc/{pid}"));

    static bool IsAlive(int pid, string marker)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/stat").Split(") ", 2)[1][0] != 'Z'
                && File.ReadAllText($"/proc/{pid}/cmdline").Contains(marker);
        }
        catch (IOException) { return false; }
    }

    static async Task<bool> Until(Func<bool> done)
    {
        var until = DateTime.UtcNow + Generous;
        while (!done())
        {
            if (DateTime.UtcNow >= until) return false;
            await Task.Delay(25);
        }
        return true;
    }

    /// <summary>Never leaves the program behind, whatever the test found.</summary>
    public void Dispose()
    {
        if (File.Exists(ReadyFile) && IsRunning) try { System.Diagnostics.Process.GetProcessById(Pid).Kill(); } catch { }
        try { Directory.Delete(_folder, true); } catch { }
    }
}
