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
        var port = DevPort;
        _dev.Stop();

        var opened = await PreviewTunnel.Open(new OpenPreviewTunnel("t2", 11, port), Server, "a-token", workspace: null, harnessPid: null, sandbox: true, handler: null, log: _ => { });

        Assert.Equal((false, $"Nothing is listening on localhost:{port} in the thread's workspace."), (opened.Ok, opened.Problem));
    }

    public async ValueTask DisposeAsync() { _dev.Stop(); await _server.DisposeAsync(); }
}
