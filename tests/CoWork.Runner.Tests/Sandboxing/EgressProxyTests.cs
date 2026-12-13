using System.Net;
using System.Net.Sockets;
using System.Text;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>A sandbox's ways out: the egress proxy on real unix sockets, a real TCP "internet" on loopback.</summary>
public class EgressProxyTests : IAsyncDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-eg-{Guid.NewGuid():N}");
    readonly StandInWeb _web = new();
    readonly Refusals _refused = new();

    public EgressProxyTests() { Directory.CreateDirectory(_dir); }
    public async ValueTask DisposeAsync() { _web.Dispose(); await Task.Yield(); try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>A tiny web server: remembers each request's head and answers "hello from &lt;path&gt;".</summary>
    sealed class StandInWeb : IDisposable
    {
        readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        readonly System.Collections.Concurrent.ConcurrentQueue<string> _heads = new();
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public StandInWeb()
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c; try { c = await _listener.AcceptTcpClientAsync(); } catch { return; }
                    _ = Task.Run(async () =>
                    {
                        using (c)
                        {
                            var s = c.GetStream(); var buf = new byte[8192]; var n = 0;
                            while (!Encoding.ASCII.GetString(buf, 0, n).Contains("\r\n\r\n")) { var r = await s.ReadAsync(buf.AsMemory(n)); if (r == 0) return; n += r; }
                            var head = Encoding.ASCII.GetString(buf, 0, n); _heads.Enqueue(head);
                            var path = head.Split(' ')[1];
                            var body = Encoding.UTF8.GetBytes("hello from " + path);
                            await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                            await s.WriteAsync(body);
                        }
                    });
                }
            });
        }

        /// <summary>The head of the first request that reached it.</summary>
        public string TheRequestItGot() => _heads.TryDequeue(out var head) ? head : throw new InvalidOperationException("No request reached the web server.");

        public void Dispose() => _listener.Stop();
    }

    /// <summary>What the proxy reported to the server as refused, with a signal for when enough arrived.</summary>
    sealed class Refusals
    {
        readonly List<(string Host, int Port)> _seen = new();
        readonly TaskCompletionSource _enough = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int _waitingFor = int.MaxValue;

        public Task Report(string host, int port)
        {
            lock (_seen) { _seen.Add((host, port)); if (_seen.Count >= _waitingFor) _enough.TrySetResult(); }
            return Task.CompletedTask;
        }

        public List<(string Host, int Port)> Seen { get { lock (_seen) return _seen.ToList(); } }

        /// <summary>Waits until <paramref name="count"/> refusals were reported.</summary>
        public async Task<List<(string Host, int Port)>> WaitFor(int count)
        {
            lock (_seen) { _waitingFor = count; if (_seen.Count >= count) _enough.TrySetResult(); }
            await _enough.Task.WaitAsync(TimeSpan.FromSeconds(30));
            return Seen;
        }
    }

    async Task<EgressProxy> AProxyFor(params string[] networkList)
    {
        var p = new EgressProxy(Path.Combine(_dir, "sb-1"), $"http://127.0.0.1:{_web.Port}", "thread-token-of-42", networkList, _refused.Report);
        await p.Start();
        return p;
    }

    /// <summary>What a client in the sandbox sees: one raw exchange over the proxy socket.</summary>
    static async Task<string> Through(EgressProxy p, string request, string? afterConnect = null)
    {
        using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await s.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(p.Folder, EgressProxy.ProxySocket)));
        using var ns = new NetworkStream(s);
        await ns.WriteAsync(Encoding.ASCII.GetBytes(request));
        var sb = new StringBuilder(); var buf = new byte[8192];
        if (afterConnect is not null)
        {
            var r0 = await ns.ReadAsync(buf); sb.Append(Encoding.ASCII.GetString(buf, 0, r0));
            if (!sb.ToString().StartsWith("HTTP/1.1 200")) return sb.ToString();
            await ns.WriteAsync(Encoding.ASCII.GetBytes(afterConnect));
        }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        int r; while ((r = await ns.ReadAsync(buf, cts.Token)) > 0) sb.Append(Encoding.ASCII.GetString(buf, 0, r));
        return sb.ToString();
    }

    /// <summary>Clients that send CONNECT to gone0.example … gone&lt;n-1&gt;.example and hang up at once, before the answer.</summary>
    static async Task ClientsThatHangUpAtOnce(EgressProxy p, int n)
    {
        for (var i = 0; i < n; i++)
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await s.ConnectAsync(new UnixDomainSocketEndPoint(Path.Combine(p.Folder, EgressProxy.ProxySocket)));
            await s.SendAsync(Encoding.ASCII.GetBytes($"CONNECT gone{i}.example:443 HTTP/1.1\r\n\r\n"));
            s.Close();
        }
    }

    string ConnectToTheWeb => $"CONNECT localhost:{_web.Port} HTTP/1.1\r\n\r\n";
    const string ConnectToExampleCom = "CONNECT example.com:443 HTTP/1.1\r\nHost: example.com:443\r\n\r\n";

    // ---- the network list ---------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Connect_ToAListedHost_IsTunnelled()
    {
        await using var p = await AProxyFor("localhost", "*.npmjs.org");

        var ok = await Through(p, $"CONNECT localhost:{_web.Port} HTTP/1.1\r\nHost: localhost:{_web.Port}\r\n\r\n", "GET /tunnel HTTP/1.1\r\nHost: localhost\r\n\r\n");

        Assert.StartsWith("HTTP/1.1 200 Connection established", ok);
        Assert.EndsWith("hello from /tunnel", ok);
    }

    [Fact]
    public async Task Connect_ToAHostNotListed_IsRefused()
    {
        await using var p = await AProxyFor("localhost", "*.npmjs.org");

        var no = await Through(p, ConnectToExampleCom);

        Assert.StartsWith("HTTP/1.1 403 Forbidden", no);
    }

    [Fact]
    public async Task Connect_ToAHostNotListed_SaysItIsNotOnTheProjectsNetworkList()
    {
        await using var p = await AProxyFor("localhost", "*.npmjs.org");

        var no = await Through(p, ConnectToExampleCom);

        Assert.Contains("example.com isn't on this project's network list", no);
    }

    [Fact]
    public async Task Connect_ToAHostNotListedTwiceAtOnce_IsReportedOnce()
    {
        await using var p = await AProxyFor("localhost", "*.npmjs.org");
        await Through(p, ConnectToExampleCom);

        await Through(p, "CONNECT example.com:443 HTTP/1.1\r\n\r\n");               // tried again at once: refused, not reported again

        Assert.Equal(new[] { ("example.com", 443) }, _refused.Seen);
    }

    [Theory]
    [InlineData("registry.npmjs.org", true)]
    [InlineData("npmjs.org.evil.example", false)]
    [InlineData("example.com", false)]
    public async Task Listed_AHost_MatchesTheNetworkListsWildcards(string host, bool listed)
    {
        await using var p = await AProxyFor("localhost", "*.npmjs.org");

        Assert.Equal(listed, p.Listed(host));
    }

    [Fact]
    public async Task Connect_WhenTheClientHangsUpBeforeTheAnswer_IsStillReported()
    {
        // a live check had the pool log "refused example.com:443" and never tell the server: the client was gone, writing the 403 threw,
        // and the report after it never ran. Ten clients that send CONNECT and hang up at once: every host is reported.
        await using var p = await AProxyFor();

        await ClientsThatHangUpAtOnce(p, 10);
        var reported = await _refused.WaitFor(10);

        Assert.Equal(new[] { "gone0.example", "gone1.example", "gone2.example", "gone3.example", "gone4.example", "gone5.example", "gone6.example", "gone7.example", "gone8.example", "gone9.example" }.ToHashSet(),
            reported.Select(r => r.Host).ToHashSet());
    }

    // ---- allowed by whoever answers ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Allow_Once_OpensOneConnection()
    {
        await using var p = await AProxyFor();

        p.Allow("localhost", once: true);

        Assert.StartsWith("HTTP/1.1 200", await Through(p, ConnectToTheWeb, "GET /once HTTP/1.1\r\n\r\n"));
    }

    [Fact]
    public async Task Allow_Once_RefusesTheConnectionAfterIt()
    {
        await using var p = await AProxyFor();
        p.Allow("localhost", once: true);
        await Through(p, ConnectToTheWeb, "GET /once HTTP/1.1\r\n\r\n");

        var after = await Through(p, ConnectToTheWeb);

        Assert.StartsWith("HTTP/1.1 403", after);
    }

    [Fact]
    public async Task Allow_ForTheThread_OpensEveryConnectionAfterIt()
    {
        await using var p = await AProxyFor();
        p.Allow("localhost", once: true);
        await Through(p, ConnectToTheWeb, "GET /once HTTP/1.1\r\n\r\n");

        p.Allow("localhost", once: false);

        Assert.StartsWith("HTTP/1.1 200", await Through(p, ConnectToTheWeb, "GET /a HTTP/1.1\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 200", await Through(p, ConnectToTheWeb, "GET /b HTTP/1.1\r\n\r\n"));
    }

    // ---- plain http ---------------------------------------------------------------------------------------------------------------------

    string APlainHttpGet => $"GET http://localhost:{_web.Port}/docs?q=1 HTTP/1.1\r\nHost: localhost:{_web.Port}\r\nProxy-Connection: keep-alive\r\nProxy-Authorization: Basic eA==\r\nConnection: keep-alive\r\nAccept: */*\r\n\r\n";

    [Fact]
    public async Task Get_ToAListedHost_IsAnswered()
    {
        await using var p = await AProxyFor("localhost");

        var res = await Through(p, APlainHttpGet);

        Assert.EndsWith("hello from /docs?q=1", res);
    }

    [Fact]
    public async Task Get_ToAListedHost_GoesOnInOriginForm()
    {
        await using var p = await AProxyFor("localhost");

        await Through(p, APlainHttpGet);

        Assert.StartsWith("GET /docs?q=1 HTTP/1.1\r\n", _web.TheRequestItGot());
    }

    [Fact]
    public async Task Get_ToAListedHost_GoesOnWithoutProxyHeaders()
    {
        await using var p = await AProxyFor("localhost");

        await Through(p, APlainHttpGet);

        Assert.DoesNotContain("Proxy-", _web.TheRequestItGot());
    }

    [Fact]
    public async Task Get_ToAListedHost_GoesOnOneRequestPerConnection()
    {
        await using var p = await AProxyFor("localhost");

        await Through(p, APlainHttpGet);

        var head = _web.TheRequestItGot();
        Assert.Contains("Connection: close", head);
        Assert.DoesNotContain("keep-alive", head);
    }

    [Fact]
    public async Task Get_ToAListedHost_KeepsTheOtherHeaders()
    {
        await using var p = await AProxyFor("localhost");

        await Through(p, APlainHttpGet);

        Assert.Contains("Accept: */*", _web.TheRequestItGot());
    }

    // ---- the server socket --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheServerSocket_ReachesTheServerWhateverTheListSays()
    {
        await using var p = await AProxyFor();           // nothing listed
        using var sandbox = InsideTheSandbox.AClient(Path.Combine(p.Folder, EgressProxy.ServerSocket));

        var answer = await sandbox.GetStringAsync("/gateway/v1/models");

        Assert.Equal("hello from /gateway/v1/models", answer);
    }

    [Fact]
    public async Task TheServerSocket_AddsTheThreadToken()
    {
        await using var p = await AProxyFor();
        using var sandbox = InsideTheSandbox.AClient(Path.Combine(p.Folder, EgressProxy.ServerSocket));

        await sandbox.GetStringAsync("/gateway/v1/models");

        Assert.Contains("Authorization: Bearer thread-token-of-42\r\n", _web.TheRequestItGot());
    }

    [UnixFact, System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task TheServerSocket_MayBeUsedByTheSandboxsUser()
    {
        await using var p = await AProxyFor();

        var mode = File.GetUnixFileMode(Path.Combine(p.Folder, EgressProxy.ServerSocket));

        Assert.Equal((UnixFileMode)0b110_110_110, mode & (UnixFileMode)0b111_111_111);
    }
}
