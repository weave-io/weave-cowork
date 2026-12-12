using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace CoWork.Runner.Acp;

/// <summary>
/// CoWork's tools for a personal agent's harness, without the runner's token. The runner's token never expires and opens the runner hub, where
/// whoever connects as the agent is sent all of its threads; a harness, and anything it runs, can be made to show what it was given (its config,
/// its children's environment). So the harness gets this relay on 127.0.0.1 instead, with a credential of its own for one thread: the relay
/// checks it, and posts to CoWork's endpoint with the runner's token and that thread (whatever thread the harness names). A credential works
/// only while this runner serves the thread's harness session, and only here: it is revoked when the runner replaces that harness process with a new one,
/// and the relay stops with the runner. A sandbox doesn't need it: its token is the thread token, for its own thread only.
/// </summary>
public sealed class LocalMcp : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly HttpClient _http;
    private readonly string _server, _token;
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _threadOf = new();          // credential → its thread
    private readonly Dictionary<long, string> _credentialOf = new();
    private readonly Task _serving;
    public Action<string>? Log;

    /// <summary>Where the harness reaches CoWork's tools: <c>http://127.0.0.1:&lt;port&gt;/mcp</c>.</summary>
    public string Url { get; }

    private LocalMcp(HttpListener listener, int port, string serverMcpUrl, string runnerToken, HttpMessageHandler? handler)
    {
        _listener = listener; _server = serverMcpUrl; _token = runnerToken;
        Url = $"http://127.0.0.1:{port}/mcp";
        _http = new HttpClient(handler ?? new SocketsHttpHandler()) { Timeout = TimeSpan.FromMinutes(5) };
        _serving = Task.Run(Serve);
    }

    /// <summary>Starts the relay on a free loopback port, for CoWork's endpoint at <paramref name="serverMcpUrl"/>.</summary>
    public static LocalMcp Start(string serverMcpUrl, string runnerToken, HttpMessageHandler? handler = null)
    {
        for (var attempt = 0; ; attempt++)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try { listener.Start(); return new LocalMcp(listener, port, serverMcpUrl, runnerToken, handler); }
            catch (HttpListenerException) when (attempt < 10) { listener.Close(); }           // taken between the probe and the start
        }
    }

    /// <summary>The thread's credential for this relay (the same one each time, until it's revoked).</summary>
    public string CredentialFor(long thread)
    {
        lock (_gate)
        {
            if (_credentialOf.TryGetValue(thread, out var known)) return known;
            var c = "cowork-local-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            _credentialOf[thread] = c; _threadOf[c] = thread;
            return c;
        }
    }

    /// <summary>The thread's credential stops working (its harness session is gone).</summary>
    public void Revoke(long thread)
    {
        lock (_gate) if (_credentialOf.Remove(thread, out var c)) _threadOf.Remove(c);
    }

    private long? ThreadOf(string? authorization)
    {
        if (authorization is not { } h || !h.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        lock (_gate) return _threadOf.TryGetValue(h[7..].Trim(), out var t) ? t : null;
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            _ = Task.Run(() => Relay(ctx));
        }
    }

    private static readonly string[] Passed = { "Accept", "Mcp-Session-Id", "MCP-Protocol-Version", "Last-Event-ID" };

    private async Task Relay(HttpListenerContext ctx)
    {
        var res = ctx.Response;
        try
        {
            if (ctx.Request.Url?.AbsolutePath.TrimEnd('/') != "/mcp") { res.StatusCode = 404; return; }
            if (ThreadOf(ctx.Request.Headers["Authorization"]) is not { } thread)
            {
                res.StatusCode = 401; res.ContentType = "application/json";
                await res.OutputStream.WriteAsync("{\"error\":\"CoWork's tools here take the credential this runner gave the harness session.\"}"u8.ToArray());
                return;
            }
            using var up = new HttpRequestMessage(new HttpMethod(ctx.Request.HttpMethod), _server);
            if (ctx.Request.HasEntityBody)
            {
                using var body = new MemoryStream(); await ctx.Request.InputStream.CopyToAsync(body);
                up.Content = new ByteArrayContent(body.ToArray());
                up.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(ctx.Request.ContentType ?? "application/json");
            }
            foreach (var name in Passed) if (ctx.Request.Headers[name] is { } v) up.Headers.TryAddWithoutValidation(name, v);
            up.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            up.Headers.TryAddWithoutValidation("X-Cowork-Thread", thread.ToString());
            using var answer = await _http.SendAsync(up);
            var bytes = await answer.Content.ReadAsByteArrayAsync();
            res.StatusCode = (int)answer.StatusCode;
            if (answer.Content.Headers.ContentType is { } type) res.ContentType = type.ToString();
            if (answer.Headers.TryGetValues("Mcp-Session-Id", out var session)) res.Headers["Mcp-Session-Id"] = session.First();
            await res.OutputStream.WriteAsync(bytes);
        }
        catch (Exception e)
        {
            Log?.Invoke($"CoWork's tools: couldn't relay a call ({e.Message})");
            try { res.StatusCode = 502; } catch { }
        }
        finally { try { res.Close(); } catch { } }
    }

    public async ValueTask DisposeAsync()
    {
        try { _listener.Stop(); _listener.Close(); } catch { }
        try { await _serving; } catch { }
        _http.Dispose();
    }
}
