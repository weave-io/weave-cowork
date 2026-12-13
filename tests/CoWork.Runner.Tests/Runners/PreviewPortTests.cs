using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace CoWork.Runner.Tests.Runners;

/// <summary>Which loopback ports a runner on a person's machine relays for Preview: only one served by a program started in the thread's
/// workspace or by its harness; anything else on the machine is refused. Real processes (python3's http.server) on real ports.</summary>
public sealed class PreviewPortTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-preview-{Guid.NewGuid():N}");
    readonly List<Process> _started = new();
    string Workspace => Path.Combine(_dir, "worktrees", "checkout-app", "tax-apis-1");
    string Elsewhere => Path.Combine(_dir, "elsewhere");

    public PreviewPortTests() { Directory.CreateDirectory(Workspace); Directory.CreateDirectory(Elsewhere); }

    static int AFreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

    /// <summary>Starts <paramref name="script"/> with sh in <paramref name="cwd"/> and waits until something answers on <paramref name="port"/>.</summary>
    async Task<Process> Start(string cwd, string script, int port)
    {
        var p = Process.Start(new ProcessStartInfo("sh", ["-c", script]) { WorkingDirectory = cwd, RedirectStandardError = true, RedirectStandardOutput = true })!;
        _started.Add(p);
        var end = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            try { using var c = new TcpClient(); await c.ConnectAsync(IPAddress.Loopback, port); return p; }
            catch when (DateTime.UtcNow < end) { await Task.Delay(50); }
        }
    }

    static string Serve(int port) => $"exec python3 -m http.server --bind 127.0.0.1 {port}";

    [Fact]
    public async Task Refusal_ForADevServerStartedInTheWorkspace_IsNone()
    {
        if (!OperatingSystem.IsLinux()) return;
        var port = AFreePort();
        await Start(Workspace, Serve(port), port);

        Assert.Null(await PreviewPorts.Refusal(port, Workspace, harnessPid: null));
    }

    [Fact]
    public async Task Refusal_ForAProgramStartedElsewhereOnTheMachine_SaysPreviewWontShowIt()
    {
        if (!OperatingSystem.IsLinux()) return;
        var port = AFreePort();
        await Start(Elsewhere, Serve(port), port);

        Assert.Equal($"localhost:{port} is served by a program that wasn't started in the thread's workspace, so Preview won't show it.",
            await PreviewPorts.Refusal(port, Workspace, harnessPid: null));
    }

    [Fact]
    public async Task Refusal_ForAProgramTheHarnessStartedElsewhere_IsNone()
    {
        if (!OperatingSystem.IsLinux()) return;
        var port = AFreePort();
        var harness = await Start(Elsewhere, $"python3 -m http.server --bind 127.0.0.1 {port} & wait", port);

        Assert.Null(await PreviewPorts.Refusal(port, Workspace, harnessPid: harness.Id));
    }

    [Fact]
    public async Task Refusal_ForAPortNothingListensOn_SaysSo()
    {
        if (!OperatingSystem.IsLinux()) return;
        var port = AFreePort();

        Assert.Equal($"Nothing in the thread's workspace is listening on localhost:{port}.", await PreviewPorts.Refusal(port, Workspace, harnessPid: null));
    }

    public void Dispose()
    {
        foreach (var p in _started) { try { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } catch { } p.Dispose(); }
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}
