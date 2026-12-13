using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Yarp.ReverseProxy.Forwarder;

namespace CoWork.Runner;

/// <summary>
/// A sandbox's <c>server.sock</c>, on the pool host: an HTTP server (Kestrel on the unix socket) that sends every request from the sandbox on to
/// the CoWork server with the sandbox's thread token as its <c>Authorization</c>, replacing whatever the sandbox sent. The thread token stays on
/// the pool host: nothing in the sandbox (the runner, the harness, any tool it runs) holds it. WebSocket upgrades (the runner hub) and streamed
/// answers (the model gateway) pass through, and the server is reached at its own URL, so a pool enrolled against an https server serves
/// sandboxes too.
/// </summary>
public sealed class ServerForwarder : IAsyncDisposable
{
    /// <summary>What the runner and the harness in a sandbox send as their token: the pool host replaces it with the thread token.</summary>
    public const string SandboxCredential = "added-by-the-pool";

    private readonly WebApplication _app;
    private readonly HttpMessageInvoker _upstream;

    private ServerForwarder(WebApplication app, HttpMessageInvoker upstream) { _app = app; _upstream = upstream; }

    /// <summary>Listens on <paramref name="socketPath"/> (0666, so the sandbox's user can connect) and forwards to <paramref name="server"/>.</summary>
    public static async Task<ServerForwarder> Start(string socketPath, string server, string threadToken, Action<string>? log = null)
    {
        if (File.Exists(socketPath)) File.Delete(socketPath);
        var b = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        b.WebHost.UseKestrelCore().ConfigureKestrel(k =>
        {
            k.ListenUnixSocket(socketPath);
            k.Limits.MaxRequestBodySize = null;          // the server decides how big a request may be
        });
        b.Services.AddLogging();
        b.Services.AddHttpForwarder();
        var app = b.Build();
        var upstream = new HttpMessageInvoker(new SocketsHttpHandler
        {
            UseProxy = false, AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None, UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(15), ActivityHeadersPropagator = null,
        });
        var forwarder = app.Services.GetRequiredService<IHttpForwarder>();
        var transformer = new WithThreadToken(threadToken);
        var destination = server.TrimEnd('/');
        app.Run(async ctx =>
        {
            var error = await forwarder.SendAsync(ctx, destination, upstream, ForwarderRequestConfig.Empty, transformer);
            // only the server being out of reach is worth a line: the sandbox hanging up (a suspend, a harness cancelling a call) is not
            if (error is ForwarderError.Request or ForwarderError.RequestTimedOut or ForwarderError.ResponseHeaders && !ctx.RequestAborted.IsCancellationRequested)
                log?.Invoke($"couldn't reach the server for {ctx.Request.Method} {ctx.Request.Path}: {ctx.Features.Get<IForwarderErrorFeature>()?.Exception?.Message ?? error.ToString()}");
        });
        await app.StartAsync();
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(socketPath, (UnixFileMode)0b110_110_110);
        return new ServerForwarder(app, upstream);
    }

    private sealed class WithThreadToken(string threadToken) : HttpTransformer
    {
        public override async ValueTask TransformRequestAsync(HttpContext ctx, HttpRequestMessage proxyRequest, string destinationPrefix, CancellationToken ct)
        {
            await base.TransformRequestAsync(ctx, proxyRequest, destinationPrefix, ct);
            proxyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", threadToken);
        }
    }

    /// <summary>Closes the way at once: open connections (the runner hub's WebSocket among them) are cut, not drained.</summary>
    public async ValueTask DisposeAsync()
    {
        try { await _app.StopAsync(new CancellationToken(canceled: true)); } catch { }
        await _app.DisposeAsync();
        _upstream.Dispose();
    }
}

/// <summary>What the runner in a sandbox sends to the server as its token, and what the harness's model provider is given as its key.</summary>
public static class SandboxCredentials
{
    /// <summary>A pool that keeps the thread token (this one) passes none in: both are <see cref="ServerForwarder.SandboxCredential"/>, which the
    /// pool replaces. A pool from before passed it in <c>COWORK_THREAD_TOKEN</c> through a plain pipe: then the runner sends it and the harness
    /// names the variable, as they did then.</summary>
    public static (string Token, string ModelKey) From(string? threadTokenFromAnOlderPool) =>
        string.IsNullOrEmpty(threadTokenFromAnOlderPool)
            ? (ServerForwarder.SandboxCredential, ServerForwarder.SandboxCredential)
            : (threadTokenFromAnOlderPool, "{env:COWORK_THREAD_TOKEN}");
}
