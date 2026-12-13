using System.Collections.Concurrent;
using System.Net.WebSockets;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>The runner serving the agent in the thread isn't connected: who the preview waits for ("researcher's runner", "pool-01").</summary>
public sealed class PreviewWaitingException(string waitingFor) : Exception($"Waiting for {waitingFor}.") { public string WaitingFor { get; } = waitingFor; }

/// <summary>The runner wouldn't or couldn't open the tunnel: nothing listens on the port, or what does wasn't started in the workspace.</summary>
public sealed class PreviewRefusedException(string why) : Exception(why);

/// <summary>
/// The server's side of preview tunnels (the Workspace view's OpenPreviewTunnel, docs/architecture/model/contexts/runners.c4): one TCP
/// connection to a dev server in a thread's workspace, as a stream. It asks the runner serving the agent in the thread (its own, or its
/// sandbox's) over the runner hub to connect to the port, then waits for the runner's WebSocket at /api/runner/tunnels/{id}, which carries the
/// connection's bytes. A tunnel is asked for by the server only, its id is used once, and the runner opens it with its own token for that thread
/// (a sandbox's thread token is added by its pool's server.sock): nothing reaches a workspace that the server didn't ask for.
/// </summary>
public sealed class PreviewTunnels(Db db, WorkspaceViews views, IHubContext<RunnerHub> hub, ILogger<PreviewTunnels> log)
{
    public static TimeSpan OpenTimeout = TimeSpan.FromSeconds(20);

    private sealed record Pending(long AgentId, long ThreadId, TaskCompletionSource<Stream> Tunnel);
    private readonly ConcurrentDictionary<string, Pending> _pending = new();

    /// <summary>A new connection to the dev server on <paramref name="port"/> in the agent's workspace in the thread.</summary>
    public async Task<Stream> Open(long threadId, long agentId, int port, CancellationToken ct)
    {
        var at = views.Locate(threadId, agentId) ?? throw new PreviewRefusedException("That agent is no longer on this server.");
        if (at.Connection is null) throw new PreviewWaitingException(at.WaitingFor);
        var id = Guid.NewGuid().ToString("N");
        var pending = new Pending(agentId, threadId, new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously));
        _pending[id] = pending;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(OpenTimeout);
            PreviewTunnelOpened opened;
            try
            {
                var w = at.Workspace;
                opened = await hub.Clients.Client(at.Connection).InvokeAsync<PreviewTunnelOpened>(WorkspaceView.OpenPreviewTunnel,
                    new OpenPreviewTunnel(id, threadId, port, w.ProjectId, w.ThreadWorkspace, w.AgentFolder), cts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PreviewRefusedException("The runner didn't answer in time."); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogInformation("agent {AgentId}'s runner couldn't open a preview tunnel in thread {ThreadId}: {Message}", agentId, threadId, e.Message);
                throw new PreviewRefusedException("This agent's runner can't relay a preview: it's older than this server. Update cowork-runner on its machine.");
            }
            if (!opened.Ok) throw new PreviewRefusedException(opened.Problem ?? $"The runner couldn't reach localhost:{port}.");
            try { return await pending.Tunnel.Task.WaitAsync(cts.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PreviewRefusedException("The runner's tunnel didn't arrive in time."); }
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public static void Map(WebApplication app) =>
        app.Map(WorkspaceView.TunnelRoute + "{id}", (string id, HttpContext ctx, PreviewTunnels t) => t.Accept(id, ctx));

    /// <summary>The runner's end of a tunnel: its token for the thread the tunnel was asked for, a WebSocket, held open until the stream is done.</summary>
    private async Task Accept(string id, HttpContext ctx)
    {
        Mcp.Caller? who;
        using (var c = db.Open()) who = Mcp.Authenticate(c, ctx.Request.Headers.Authorization.ToString(), ctx.Request.Headers["X-Cowork-Thread"].ToString());
        if (who is null) { ctx.Response.StatusCode = 401; return; }
        if (!_pending.TryGetValue(id, out var p) || p.AgentId != who.AgentId || p.ThreadId != who.ThreadId) { ctx.Response.StatusCode = 404; return; }
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new TunnelStream(WebSocketStream.Create(ws, WebSocketMessageType.Binary, ownsWebSocket: true), () => done.TrySetResult());
        if (!p.Tunnel.TrySetResult(stream)) { await stream.DisposeAsync(); return; }
        try { await done.Task.WaitAsync(ctx.RequestAborted); }
        catch (OperationCanceledException) { await stream.DisposeAsync(); }
    }

    /// <summary>A tunnel's stream: the WebSocket's bytes, saying when whoever uses it is done, so its request can end.</summary>
    private sealed class TunnelStream(Stream inner, Action done) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken ct) => inner.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => inner.ReadAsync(buffer, ct);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.ReadAsync(buffer, offset, count, ct);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => inner.WriteAsync(buffer, ct);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => inner.WriteAsync(buffer, offset, count, ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) { try { inner.Dispose(); } finally { done(); } } base.Dispose(disposing); }
        public override async ValueTask DisposeAsync() { try { await inner.DisposeAsync(); } finally { done(); } GC.SuppressFinalize(this); }
    }
}
