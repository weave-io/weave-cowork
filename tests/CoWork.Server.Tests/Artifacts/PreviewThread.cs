using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A pretend dev server on loopback (researcher's "npm run dev"): it answers every request with a small page titled "Lumen shop" and
/// remembers the requests it was sent.</summary>
sealed class FakeDevServer : IAsyncDisposable
{
    readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    readonly CancellationTokenSource _stop = new();
    public readonly System.Collections.Concurrent.ConcurrentQueue<string> Requests = new();
    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
    public string Page = "<!doctype html><title>Lumen shop</title><h1>Checkout</h1>";

    public FakeDevServer() { _listener.Start(); _ = Accept(); }

    async Task Accept()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener.AcceptTcpClientAsync(_stop.Token); } catch { return; }
            _ = Task.Run(async () =>
            {
                using (c)
                {
                    var s = c.GetStream();
                    var head = new StringBuilder(); var buf = new byte[1];
                    while (!head.ToString().EndsWith("\r\n\r\n") && await s.ReadAsync(buf) == 1) head.Append((char)buf[0]);
                    Requests.Enqueue(head.ToString());
                    var body = Encoding.UTF8.GetBytes(Page);
                    await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    await s.WriteAsync(body);
                }
            });
        }
    }

    public async ValueTask DisposeAsync() { _stop.Cancel(); _listener.Stop(); await Task.CompletedTask; }
}

/// <summary>reviewer, Alex's personal agent, on cowork/tax-apis in Alex's thread (<see cref="ChangesThread"/>), with a dev server on loopback
/// that its runner relays: on OpenPreviewTunnel it connects to the port and opens the tunnel's WebSocket to the server, as cowork-runner does.</summary>
sealed record PreviewThread(ChangesThread T, FakeDevServer Dev) : IAsyncDisposable
{
    public TeamAgentWorld W => T.W;
    public FakeRunner Reviewer => T.Reviewer;
    public long Thread => T.Thread;

    public static async Task<PreviewThread> ReviewerServesTheShop()
    {
        var t = await ChangesThread.ReviewerOnTaxApis();
        var dev = new FakeDevServer();
        t.Reviewer.Workspace.Tunnel = r => Relay(t.W.App, t.Reviewer.Token, r);
        return new PreviewThread(t, dev);
    }

    /// <summary>What cowork-runner does for a tunnel: the dev server's connection, then the WebSocket, bytes both ways.</summary>
    public static async Task<PreviewTunnelOpened> Relay(TestApp app, string token, OpenPreviewTunnel r)
    {
        var tcp = new TcpClient();
        try { await tcp.ConnectAsync(IPAddress.Loopback, r.Port); }
        catch { tcp.Dispose(); return new PreviewTunnelOpened(false, $"Nothing is listening on localhost:{r.Port} in the thread's workspace."); }
        _ = Task.Run(async () =>
        {
            using (tcp)
            {
                var client = app.Server.CreateWebSocketClient();
                client.ConfigureRequest = q => { q.Headers["Authorization"] = "Bearer " + token; q.Headers["X-Cowork-Thread"] = r.ThreadId.ToString(); };
                using var ws = await client.ConnectAsync(new Uri(new Uri(app.Server.BaseAddress.ToString().Replace("http://", "ws://")), WorkspaceView.TunnelRoute + r.TunnelId), CancellationToken.None);
                await using var tunnel = WebSocketStream.Create(ws, WebSocketMessageType.Binary, ownsWebSocket: false);
                var dev = tcp.GetStream();
                await Task.WhenAny(dev.CopyToAsync(tunnel), tunnel.CopyToAsync(dev));
                try { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); } catch { }
            }
        });
        return new PreviewTunnelOpened(true);
    }

    public Task<(string Text, bool Error)> OpenPreview(object? input = null) =>
        McpCall.Tool(W.App, Reviewer.Token, "cowork_canvas_open", new { kind = "preview", input = input ?? new { port = Dev.Port } }, Thread);

    public async Task<JsonElement> Preview(Person who, long canvas = 1) => await who.Http.GetFromJsonAsync<JsonElement>($"/api/canvases/{canvas}/preview");

    /// <summary>A browser's request to a preview's address (its host is the preview's own).</summary>
    public async Task<HttpResponseMessage> Visit(string address, string? cookie = null)
    {
        var u = new Uri(address);
        var http = W.App.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        using var req = new HttpRequestMessage(HttpMethod.Get, u.PathAndQuery);
        req.Headers.Host = u.Authority;
        if (cookie is not null) req.Headers.Add("Cookie", cookie);
        return await http.SendAsync(req);
    }

    public string AddressFor(Person who, long canvas = 1) =>
        $"http://{W.App.Services.GetRequiredService<ArtifactSigner>().PreviewLabel(canvas, who.Id)}.localhost/";

    public async ValueTask DisposeAsync() { await Dev.DisposeAsync(); await T.DisposeAsync(); }
}
