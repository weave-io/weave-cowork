using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using CoWork.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A preview tunnel carries a connection to the dev server over a WebSocket to the server, bytes as they are, both ways, and ends the
/// way the dev server ends it. A pretend server (Kestrel on loopback) takes the tunnel and sends a request through it.</summary>
public sealed class PreviewTunnelTests : IAsyncDisposable
{
    readonly WebApplication _server;
    readonly TaskCompletionSource<string> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TcpListener _dev = new(IPAddress.Loopback, 0);
    string Server => _server.Urls.First();
    int DevPort => ((IPEndPoint)_dev.LocalEndpoint).Port;

    public PreviewTunnelTests()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        _server = b.Build();
        _server.UseWebSockets();
        // the server's end: a request for the dev server through the tunnel, and everything that comes back until the tunnel closes
        _server.Map(WorkspaceView.TunnelRoute + "{id}", async (HttpContext ctx) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await using var tunnel = WebSocketStream.Create(ws, WebSocketMessageType.Binary, ownsWebSocket: false);
            await tunnel.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost\r\n\r\n"));
            var got = new MemoryStream();
            try { await tunnel.CopyToAsync(got); _answer.TrySetResult(Encoding.ASCII.GetString(got.ToArray())); }
            catch (Exception e) { _answer.TrySetResult($"the tunnel broke after {got.Length} bytes: {e.Message}"); }
        });
        _server.StartAsync().GetAwaiter().GetResult();
        _dev.Start();
    }

    /// <summary>A dev server like python3's http.server: it answers one request as HTTP/1.0 and closes the connection at once.</summary>
    void ADevServerThatClosesAfterItsAnswer() => _ = Task.Run(async () =>
    {
        using var c = await _dev.AcceptTcpClientAsync();
        var s = c.GetStream();
        var head = new StringBuilder(); var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n") && await s.ReadAsync(one) == 1) head.Append((char)one[0]);
        await s.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\nContent-Type: text/html\r\n\r\n<title>Lumen shop</title>"));
    });

    [Fact]
    public async Task Open_ToADevServerThatClosesAfterItsAnswer_CarriesTheWholeAnswer()
    {
        ADevServerThatClosesAfterItsAnswer();

        var opened = await PreviewTunnel.Open(new OpenPreviewTunnel("t1", 11, DevPort), Server, "a-token", workspace: null, harnessPid: null, sandbox: true, handler: null, log: _ => { });

        Assert.True(opened.Ok, opened.Problem);
        Assert.Equal("HTTP/1.0 200 OK\r\nContent-Type: text/html\r\n\r\n<title>Lumen shop</title>", await _answer.Task.WaitAsync(TimeSpan.FromSeconds(15)));
    }

    [Fact]
    public async Task Open_ToAPortNothingListensOn_SaysSo()
    {
        using var nothing = new APortNothingListensOn();

        var opened = await PreviewTunnel.Open(new OpenPreviewTunnel("t2", 11, nothing.Port), Server, "a-token", workspace: null, harnessPid: null, sandbox: true, handler: null, log: _ => { });

        Assert.Equal((false, $"Nothing is listening on localhost:{nothing.Port} in the thread's workspace."), (opened.Ok, opened.Problem));
    }

    /// <summary>Other tests start listeners on port 0 at the same time, and the system may give one of them a port another test has just
    /// freed: that made Open_ToAPortNothingListensOn_SaysSo find something listening on its port now and then.</summary>
    [Fact]
    public void APortNothingListensOn_CannotBeTakenByAnotherTestsListener()
    {
        using var nothing = new APortNothingListensOn();
        var another = new TcpListener(IPAddress.Loopback, nothing.Port);

        var e = Record.Exception(another.Start);

        another.Stop();
        Assert.IsType<SocketException>(e);
    }

    /// <summary>A port nothing listens on, held until disposed: bound on loopback, IPv4 and IPv6 (the tunnel tries both), but never listening.
    /// A connection to it is refused, and while it is held no other listener can have it.</summary>
    sealed class APortNothingListensOn : IDisposable
    {
        readonly List<Socket> _held = [];
        public int Port { get; }

        public APortNothingListensOn()
        {
            for (var tries = 0; tries < 20; tries++)
            {
                var v4 = Unshared(AddressFamily.InterNetwork);
                v4.Bind(new IPEndPoint(IPAddress.Loopback, 0));
                var port = ((IPEndPoint)v4.LocalEndPoint!).Port;
                if (!Socket.OSSupportsIPv6) { _held.Add(v4); Port = port; return; }
                var v6 = Unshared(AddressFamily.InterNetworkV6);
                try { v6.Bind(new IPEndPoint(IPAddress.IPv6Loopback, port)); _held.AddRange([v4, v6]); Port = port; return; }
                catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressNotAvailable) { v6.Dispose(); _held.Add(v4); Port = port; return; } // no ::1 here
                catch (SocketException) { v6.Dispose(); v4.Dispose(); } // something listens on [::1] at that port: try another
            }
            throw new InvalidOperationException("No loopback port was free on both IPv4 and IPv6.");
        }

        /// <summary>A TCP socket without SO_REUSEADDR, so no other socket can bind its port while it is bound but not listening. .NET sets
        /// SO_REUSEADDR as it binds any socket made with ProtocolType.Tcp on Linux; one made with Unspecified is still TCP (a stream socket,
        /// protocol 0) but is left alone.</summary>
        static Socket Unshared(AddressFamily family) => new(family, SocketType.Stream, ProtocolType.Unspecified);

        public void Dispose() { foreach (var s in _held) s.Dispose(); }
    }

    public async ValueTask DisposeAsync() { _dev.Stop(); await _server.DisposeAsync(); }
}
