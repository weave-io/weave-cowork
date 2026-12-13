using System.Net.Sockets;
using System.Net.WebSockets;

namespace CoWork.Runner.Tests.Support;

/// <summary>What a process in a sandbox reaches the server with: HTTP and WebSockets over the pool's server.sock (the sandbox's runner offers
/// it on 127.0.0.1:3129, the address the sandbox's clients use).</summary>
public static class InsideTheSandbox
{
    static SocketsHttpHandler OverTheSocket(string serverSocket) => new()
    {
        ConnectCallback = async (_, ct) =>
        {
            var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await s.ConnectAsync(new UnixDomainSocketEndPoint(serverSocket), ct);
            return new NetworkStream(s, ownsSocket: true);
        },
    };

    /// <summary>An HTTP client in the sandbox, its requests going through <paramref name="serverSocket"/>.</summary>
    public static HttpClient AClient(string serverSocket) =>
        new(OverTheSocket(serverSocket)) { BaseAddress = new Uri("http://127.0.0.1:3129"), Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>A WebSocket opened from the sandbox through <paramref name="serverSocket"/>, with whatever token the sandbox sends.</summary>
    public static async Task<ClientWebSocket> AWebSocket(string serverSocket, string path, string? token = null)
    {
        var ws = new ClientWebSocket();
        if (token is not null) ws.Options.SetRequestHeader("Authorization", "Bearer " + token);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await ws.ConnectAsync(new Uri("ws://127.0.0.1:3129" + path), new HttpMessageInvoker(OverTheSocket(serverSocket)), cts.Token);
        return ws;
    }

    /// <summary>The next text message on the WebSocket.</summary>
    public static async Task<string> NextMessage(ClientWebSocket ws)
    {
        var buf = new byte[8192];
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var r = await ws.ReceiveAsync(buf, cts.Token);
        return System.Text.Encoding.UTF8.GetString(buf, 0, r.Count);
    }
}
