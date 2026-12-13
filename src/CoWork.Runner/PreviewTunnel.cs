using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using CoWork.Contracts;

namespace CoWork.Runner;

/// <summary>
/// Which loopback ports a runner on a person's machine relays for Preview (decided 13 December 2026): only one whose listening program was
/// started in the thread's workspace (its working directory is inside it) or by the thread's harness (it descends from the harness process).
/// Loopback on a person's machine is the whole machine (their databases, a running Weave Fleet), so anything else is refused, whatever the
/// agent asks for. Linux reads /proc; macOS asks lsof and ps; elsewhere nothing is relayed yet. In a sandbox this isn't asked: its loopback is
/// the thread's own.
/// </summary>
public static class PreviewPorts
{
    /// <summary>Null when the port may be relayed, else why not.</summary>
    public static async Task<string?> Refusal(int port, string? workspace, int? harnessPid)
    {
        if (workspace is null) return "The thread's workspace isn't on this machine yet.";
        IReadOnlyList<int> pids;
        if (OperatingSystem.IsLinux()) pids = LinuxListeners(port);
        else if (OperatingSystem.IsMacOS()) pids = await MacListeners(port);
        else return "Preview can't tell which program listens on a port on this machine's system yet, so it relays none.";
        if (pids.Count == 0) return $"Nothing in the thread's workspace is listening on localhost:{port}.";
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspace));
        foreach (var pid in pids)
        {
            var cwd = OperatingSystem.IsLinux() ? LinuxCwd(pid) : await MacCwd(pid);
            if (cwd is not null && (cwd == root || cwd.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))) return null;
            if (harnessPid is { } h && await Descends(pid, h)) return null;
        }
        return $"localhost:{port} is served by a program that wasn't started in the thread's workspace, so Preview won't show it.";
    }

    static async Task<bool> Descends(int pid, int ancestor)
    {
        for (var (p, steps) = (pid, 0); p > 1 && steps < 64; steps++)
        {
            if (p == ancestor) return true;
            var parent = OperatingSystem.IsLinux() ? LinuxParent(p) : await MacParent(p);
            if (parent is not { } next || next == p) return false;
            p = next;
        }
        return false;
    }

    // ---- Linux: /proc/net/tcp{,6} for the listening sockets' inodes, /proc/<pid>/fd for whose they are ----

    internal static IReadOnlyList<int> LinuxListeners(int port)
    {
        var inodes = new HashSet<string>();
        foreach (var table in new[] { "/proc/net/tcp", "/proc/net/tcp6" })
        {
            string[] lines;
            try { lines = File.ReadAllLines(table); } catch { continue; }
            foreach (var line in lines.Skip(1))
            {
                var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (f.Length < 10 || f[3] != "0A") continue;                       // 0A: LISTEN
                var local = f[1];
                if (int.Parse(local[(local.LastIndexOf(':') + 1)..], NumberStyles.HexNumber) == port) inodes.Add(f[9]);
            }
        }
        if (inodes.Count == 0) return [];
        var pids = new List<int>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), out var pid)) continue;
            try
            {
                foreach (var fd in Directory.EnumerateFileSystemEntries(Path.Combine(dir, "fd")))
                    if (new FileInfo(fd).LinkTarget is { } target && target.StartsWith("socket:[") && inodes.Contains(target[8..^1])) { pids.Add(pid); break; }
            }
            catch { /* another user's process, or gone */ }
        }
        return pids;
    }

    static string? LinuxCwd(int pid) { try { return new DirectoryInfo($"/proc/{pid}/cwd").LinkTarget; } catch { return null; } }

    static int? LinuxParent(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var f = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');      // after "(comm) ": state, ppid, …
            return int.Parse(f[1], CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    // ---- macOS: lsof and ps ----

    static async Task<IReadOnlyList<int>> MacListeners(int port) =>
        (await Run("lsof", "-nP", $"-iTCP:{port}", "-sTCP:LISTEN", "-t")).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => int.TryParse(l.Trim(), out var p) ? p : 0).Where(p => p > 0).Distinct().ToList();

    static async Task<string?> MacCwd(int pid) =>
        (await Run("lsof", "-a", "-p", pid.ToString(CultureInfo.InvariantCulture), "-d", "cwd", "-Fn")).Split('\n').FirstOrDefault(l => l.StartsWith('n'))?[1..];

    static async Task<int?> MacParent(int pid) =>
        int.TryParse((await Run("ps", "-o", "ppid=", "-p", pid.ToString(CultureInfo.InvariantCulture))).Trim(), out var p) ? p : null;

    static async Task<string> Run(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var o = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            return o;
        }
        catch { return ""; }
    }
}

/// <summary>
/// One preview tunnel (the Workspace view's OpenPreviewTunnel): a TCP connection to the dev server on loopback, carried over a WebSocket to the
/// server, bytes as they are both ways. The server speaks HTTP to the dev server over it, so keep-alive, streamed answers and WebSocket
/// upgrades (hot reload) pass as they are. A sandbox opens its WebSocket through server.sock like everything else it sends: it never opens a
/// port. The runner answers once the dev server's connection is open, then connects the WebSocket.
/// </summary>
public static class PreviewTunnel
{
    public static TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    public static async Task<PreviewTunnelOpened> Open(OpenPreviewTunnel r, string server, string token, string? workspace, int? harnessPid, bool sandbox,
        Func<HttpMessageHandler>? handler, Action<string> log)
    {
        if (r.Port is < 1 or > 65535) return new(false, "That isn't a port.");
        if (!sandbox && await PreviewPorts.Refusal(r.Port, workspace, harnessPid) is { } why) return new(false, why);
        var tcp = await ConnectLoopback(r.Port);
        if (tcp is null) return new(false, $"Nothing is listening on localhost:{r.Port} in the thread's workspace.");
        _ = Task.Run(async () =>
        {
            try { await Carry(tcp, r, server, token, handler); }
            catch (Exception e) { log($"thread {r.ThreadId}: preview tunnel to localhost:{r.Port} closed: {e.Message}"); }
            finally { tcp.Dispose(); }
        });
        return new(true);
    }

    /// <summary>The dev server on loopback: IPv4 first, then IPv6 (Vite and others often listen on ::1 for "localhost").</summary>
    static async Task<TcpClient?> ConnectLoopback(int port)
    {
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            var c = new TcpClient(address.AddressFamily) { NoDelay = true };
            try
            {
                using var cts = new CancellationTokenSource(ConnectTimeout);
                await c.ConnectAsync(address, port, cts.Token);
                return c;
            }
            catch { c.Dispose(); }
        }
        return null;
    }

    static async Task Carry(TcpClient tcp, OpenPreviewTunnel r, string server, string token, Func<HttpMessageHandler>? handler)
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
        ws.Options.SetRequestHeader("X-Cowork-Thread", r.ThreadId.ToString(CultureInfo.InvariantCulture));
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        var uri = new Uri(server.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://") + WorkspaceView.TunnelRoute + Uri.EscapeDataString(r.TunnelId));
        using (var cts = new CancellationTokenSource(ConnectTimeout))
        {
            if (handler is not null) await ws.ConnectAsync(uri, new HttpMessageInvoker(handler()), cts.Token);
            else await ws.ConnectAsync(uri, cts.Token);
        }
        await using var tunnel = WebSocketStream.Create(ws, WebSocketMessageType.Binary, ownsWebSocket: false);
        var dev = tcp.GetStream();
        var up = dev.CopyToAsync(tunnel);
        var down = tunnel.CopyToAsync(dev);
        // whichever side ends first, end the other the same way and let it finish: the dev server closing after its answer (HTTP/1.0, as
        // python's http.server does) closes the tunnel after the answer, not before it. A pending WebSocket read is never cancelled: that
        // aborts the WebSocket and loses what was on its way.
        if (await Task.WhenAny(up, down) == up)
        {
            try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
            await Task.WhenAny(down, Task.Delay(CloseTimeout));
        }
        else
        {
            try { tcp.Client.Shutdown(SocketShutdown.Send); } catch { }
            await Task.WhenAny(up, Task.Delay(CloseTimeout));
            try { await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
        }
    }

    /// <summary>How long the other side of a tunnel gets to finish once one side has ended.</summary>
    public static TimeSpan CloseTimeout = TimeSpan.FromSeconds(10);
}
