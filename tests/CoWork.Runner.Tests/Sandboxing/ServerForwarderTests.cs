using System.Net.WebSockets;
using System.Text;
using CoWork.Runner.Tests.Support;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>
/// A sandbox's server.sock on the pool host: the thread token stays there and is added to everything the sandbox sends to the server. A real
/// Kestrel stand-in server says which token each request and WebSocket reached it with.
/// </summary>
public class ServerForwarderTests : IAsyncDisposable
{
    const string ThreadToken = "thread-token-of-42";
    // short: a socket path has a length limit
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cwf-{Guid.NewGuid():N}"[..12]);
    WebApplication? _server;
    ServerForwarder? _forwarder;

    string TheSocket => Path.Combine(_dir, "server.sock");

    /// <summary>A stand-in CoWork server: /who answers with the Authorization it got, /length with the length of the body it got, /ws is a
    /// WebSocket that first says the Authorization it was opened with, then echoes.</summary>
    async Task<string> AServer()
    {
        var b = WebApplication.CreateSlimBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        _server = b.Build();
        _server.UseWebSockets();
        _server.MapGet("/who", (HttpContext ctx) => ctx.Request.Headers.Authorization.ToString());
        _server.MapPost("/length", async (HttpContext ctx) => await ctx.Response.WriteAsync((await new StreamReader(ctx.Request.Body).ReadToEndAsync()).Length.ToString()));
        _server.Map("/ws", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            await ws.SendAsync(Encoding.UTF8.GetBytes(ctx.Request.Headers.Authorization.ToString()), WebSocketMessageType.Text, true, default);
            var buf = new byte[8192];
            while (true)
            {
                var r = await ws.ReceiveAsync(buf, default);
                if (r.MessageType == WebSocketMessageType.Close) { await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, default); return; }
                await ws.SendAsync(buf.AsMemory(0, r.Count), WebSocketMessageType.Text, true, default);
            }
        });
        await _server.StartAsync();
        return _server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
    }

    async Task<string> AForwarderTo(string server)
    {
        Directory.CreateDirectory(_dir);
        _forwarder = await ServerForwarder.Start(TheSocket, server, ThreadToken);
        return TheSocket;
    }

    async Task<string> AForwarderToTheServer() => await AForwarderTo(await AServer());

    static HttpRequestMessage AskingWho(string? token) =>
        new(HttpMethod.Get, "/who") { Headers = { Authorization = token is null ? null : new("Bearer", token) } };

    [Fact]
    public async Task ARequestFromTheSandboxWithNoToken_ReachesTheServerWithTheThreadToken()
    {
        using var sandbox = InsideTheSandbox.AClient(await AForwarderToTheServer());

        var res = await sandbox.SendAsync(AskingWho(token: null));

        Assert.Equal("Bearer " + ThreadToken, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ARequestFromTheSandboxWithATokenOfItsOwn_ReachesTheServerWithTheThreadTokenInstead()
    {
        using var sandbox = InsideTheSandbox.AClient(await AForwarderToTheServer());

        var res = await sandbox.SendAsync(AskingWho(token: "an-older-runners-token"));

        Assert.Equal("Bearer " + ThreadToken, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ASecondRequestOnTheSameConnection_ReachesTheServerWithTheThreadTokenToo()
    {
        using var sandbox = InsideTheSandbox.AClient(await AForwarderToTheServer());
        await sandbox.SendAsync(AskingWho(ServerForwarder.SandboxCredential));

        var second = await sandbox.SendAsync(AskingWho(ServerForwarder.SandboxCredential));

        Assert.Equal("Bearer " + ThreadToken, await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AChunkedBodyFromTheSandbox_ReachesTheServerWhole()
    {
        using var sandbox = InsideTheSandbox.AClient(await AForwarderToTheServer());
        var chunked = new HttpRequestMessage(HttpMethod.Post, "/length") { Content = new StringContent(new string('x', 200_000)), Headers = { TransferEncodingChunked = true } };

        var res = await sandbox.SendAsync(chunked);

        Assert.Equal("200000", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AWebSocketFromTheSandbox_IsOpenedWithTheThreadToken()
    {
        using var ws = await InsideTheSandbox.AWebSocket(await AForwarderToTheServer(), "/ws", ServerForwarder.SandboxCredential);

        Assert.Equal("Bearer " + ThreadToken, await InsideTheSandbox.NextMessage(ws));
    }

    [Fact]
    public async Task AWebSocketFromTheSandbox_CarriesMessagesBothWays()
    {
        using var ws = await InsideTheSandbox.AWebSocket(await AForwarderToTheServer(), "/ws");
        await InsideTheSandbox.NextMessage(ws);

        await ws.SendAsync(Encoding.UTF8.GetBytes("hello from the sandbox"), WebSocketMessageType.Text, true, default);

        Assert.Equal("hello from the sandbox", await InsideTheSandbox.NextMessage(ws));
    }

    [Fact]
    public async Task ARequestWhenTheServerCantBeReached_IsAnsweredBadGateway()
    {
        using var sandbox = InsideTheSandbox.AClient(await AForwarderTo("http://127.0.0.1:1"));

        var res = await sandbox.SendAsync(AskingWho(token: null));

        Assert.Equal(System.Net.HttpStatusCode.BadGateway, res.StatusCode);
    }

    public async ValueTask DisposeAsync()
    {
        if (_forwarder is not null) await _forwarder.DisposeAsync();
        if (_server is not null) await _server.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}

/// <summary>What the runner in a sandbox sends as its token and gives the harness as its model key.</summary>
public class SandboxCredentialsTests
{
    [Fact]
    public void From_WhenThePoolKeepsTheThreadToken_IsThePlaceholderThePoolReplaces()
    {
        Assert.Equal((ServerForwarder.SandboxCredential, ServerForwarder.SandboxCredential), SandboxCredentials.From(null));
    }

    [Fact]
    public void From_WhenAnOlderPoolPassedTheThreadTokenIn_SendsItAndNamesItForTheHarness()
    {
        Assert.Equal(("thread-token-of-42", "{env:COWORK_THREAD_TOKEN}"), SandboxCredentials.From("thread-token-of-42"));
    }
}
