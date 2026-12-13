using System.Net.Sockets;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Support;

/// <summary>A harness (harness_that_starts_a_server.py, for tests only) that starts a program of its own listening on a port, as an
/// agent starts a dev server in its workspace, and the program it started.</summary>
public sealed class HarnessThatStartsAServer : IDisposable
{
    static string Script => Path.Combine(AppContext.BaseDirectory, "harness_that_starts_a_server.py");
    static readonly TimeSpan Generous = TimeSpan.FromSeconds(20);

    readonly string _folder = Directory.CreateTempSubdirectory("cowork-harness-").FullName;
    public AcpAgentProcess Process { get; private set; } = null!;
    /// <summary>The program the harness started.</summary>
    public int ProgramPid { get; private set; }
    /// <summary>The port it listens on.</summary>
    public int ProgramPort { get; private set; }

    HarnessThatStartsAServer() { }

    /// <summary>A harness whose program shares its stdout and stderr, and that exits when its input ends (most do).</summary>
    public static Task<HarnessThatStartsAServer> ThatExitsOnEndOfInput() => Start("inherits", "exits");
    /// <summary>A harness whose program has its own stdio, and that exits when its input ends.</summary>
    public static Task<HarnessThatStartsAServer> ThatExitsOnEndOfInput_WithADetachedProgram() => Start("detached", "exits");
    /// <summary>A harness that keeps running after its input ends.</summary>
    public static Task<HarnessThatStartsAServer> ThatIgnoresEndOfInput() => Start("detached", "stays");
    /// <summary>A harness whose program ignores SIGTERM.</summary>
    public static Task<HarnessThatStartsAServer> WithAProgramThatIgnoresSigterm() => Start("stubborn", "exits");

    /// <summary>A harness that starts its program in a session of its own (setsid), as OpenCode starts each shell command, and
    /// exits when its input ends: the program leaves the harness's process group and outlives its parent.</summary>
    public static Task<HarnessThatStartsAServer> ThatExitsOnEndOfInput_WithAProgramInItsOwnSession() => Start("own-session", "exits");
    /// <summary>A harness that starts its program in a session of its own and keeps running after its input ends.</summary>
    public static Task<HarnessThatStartsAServer> ThatIgnoresEndOfInput_WithAProgramInItsOwnSession() => Start("own-session", "stays");

    /// <summary>A harness that starts its program the way a daemon starts itself (fork, setsid, fork again), and exits when its input ends.</summary>
    public static Task<HarnessThatStartsAServer> ThatExitsOnEndOfInput_WithADaemonisedProgram() => Start("double-fork", "exits");

    static async Task<HarnessThatStartsAServer> Start(string how, string onEndOfInput)
    {
        var h = new HarnessThatStartsAServer();
        var ready = Path.Combine(h._folder, "program");
        h.Process = AcpAgentProcess.Start(new[] { "python3", "-I", Script, ready, how, onEndOfInput }, h._folder);
        await Until(() => File.Exists(ready));
        var said = File.ReadAllText(ready).Split(' ');
        (h.ProgramPid, h.ProgramPort) = (int.Parse(said[0]), int.Parse(said[1]));
        return h;
    }

    /// <summary>Waits until the harness itself has exited.</summary>
    public Task HarnessHasExited() => Until(() => !Process.IsRunning);

    /// <summary>Waits until the program has ended; false if it is still running after a generous wait.</summary>
    public async Task<bool> ProgramEnds() { try { await Until(() => !IsAlive(ProgramPid)); return true; } catch (TimeoutException) { return false; } }

    /// <summary>Whether anything accepts connections on the program's port.</summary>
    public bool SomethingListensOnTheProgramsPort()
    {
        using var c = new TcpClient();
        try { c.Connect("127.0.0.1", ProgramPort); return true; } catch (SocketException) { return false; }
    }

    /// <summary>The program is alive while /proc has it, it isn't a zombie waiting to be reaped, and it is still ours (its command line
    /// names this harness's folder, so a reused pid doesn't count).</summary>
    bool IsAlive(int pid)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/stat").Split(") ", 2)[1][0] != 'Z'
                && File.ReadAllText($"/proc/{pid}/cmdline").Contains(_folder);
        }
        catch (IOException) { return false; }
    }

    static async Task Until(Func<bool> done)
    {
        using var cts = new CancellationTokenSource(Generous);
        while (!done())
        {
            if (cts.IsCancellationRequested) throw new TimeoutException();
            await Task.Delay(25);
        }
    }

    /// <summary>Never leaves the program behind, whatever the test found.</summary>
    public void Dispose()
    {
        if (IsAlive(ProgramPid)) try { System.Diagnostics.Process.GetProcessById(ProgramPid).Kill(); } catch { }
        try { Directory.Delete(_folder, true); } catch { }
    }
}
