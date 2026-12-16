using CoWork.Contracts;
using CoWork.Runner.Acp;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Runner;

/// <summary>One agent's connection to the server: receives deliveries, runs them through the ACP adapter, streams events back.</summary>
public sealed class ServerLink : IRunnerSink, IAsyncDisposable
{
    private readonly SavedAgent _agent;
    private readonly string _host;
    private readonly AcpAdapter _adapter;
    private readonly HubConnection _hub;
    private readonly Dictionary<string, (long Thread, TaskCompletionSource<string?> Answer)> _asks = new();
    private readonly HttpClient _http;
    private readonly LocalMcp? _relay;
    private readonly Func<HttpMessageHandler>? _handler;
    private readonly bool _sandbox;
    public event Action? Revoked;
    public Action<string> Log = Console.WriteLine;

    /// <summary>Which build this runner is (src/Directory.Build.targets stamps it), as it tells the server.</summary>
    public static readonly BuildVersion Build = BuildVersion.Of(typeof(ServerLink).Assembly);

    /// <param name="build">Which build to say this runner is (for tests); <see cref="Build"/> unless given.</param>
    public ServerLink(SavedAgent agent, string host, Func<HttpMessageHandler>? handler = null, SessionStore? sessions = null, string? agentRoot = null, string? sandboxWorkspace = null,
        IReadOnlyDictionary<string, string>? harnessEnv = null, BuildVersion? build = null)
    {
        var version = RunnerVersion.OfRunner(build ?? Build);
        _agent = agent; _host = host; _handler = handler; _sandbox = sandboxWorkspace is not null;
        var mcp = agent.Server.TrimEnd('/') + "/mcp";
        // a sandbox's token is its thread token, for that thread only; a personal agent's is the runner's own, which the harness never gets: it
        // reaches CoWork's tools through a relay on this machine, with a credential for its thread (LocalMcp)
        if (sandboxWorkspace is null) _relay = LocalMcp.Start(mcp, agent.Token, handler?.Invoke());
        _adapter = new AcpAdapter(this, sessions, agentRoot, sandboxWorkspace, harnessEnv)
        {
            Log = m => Log($"[{agent.Handle}] {m}"),
            Mcp = _relay is { } r ? new McpEndpoint(r.Url, r.CredentialFor, r.Revoke) : new McpEndpoint(mcp, agent.Token),
        };
        if (_relay is not null) _relay.Log = m => Log($"[{agent.Handle}] {m}");
        _hub = new HubConnectionBuilder()
            .WithUrl(agent.Server.TrimEnd('/') + "/hubs/runner", o =>
            {
                o.Headers["Authorization"] = "Bearer " + agent.Token;
                o.Headers["X-Cowork-Host"] = host;
                // its version as it connects (Hosting): Where agents run flags a runner older than the server; a build that knows none says nothing
                if (version.SaysACommit) o.Headers[RunnerVersion.Header] = version.ToHeader();
                if (handler is not null) o.HttpMessageHandlerFactory = _ => handler();
            })
            .WithAutomaticReconnect(new Backoff())
            .Build();
        _hub.ServerTimeout = TimeSpan.FromSeconds(30);
        _hub.KeepAliveInterval = TimeSpan.FromSeconds(3);      // the server drops a runner it hasn't heard from in 10 s
        _hub.On<DeliverMessage>("Deliver", m => { _ = Task.Run(() => _adapter.Deliver(m)); });
        _hub.On<PermissionAnswerMsg>("PermissionAnswer", a =>
        {
            lock (_asks) if (_asks.Remove(a.RequestId, out var t)) t.Answer.TrySetResult(a.OptionId);
        });
        // a 🛑 from whoever answers for the agent: its open asks in that thread are cancelled, then its harness session is
        _hub.On<StopTurn>("StopTurn", s =>
        {
            lock (_asks) foreach (var (id, ask) in _asks.Where(kv => kv.Value.Thread == s.ThreadId).ToList()) { _asks.Remove(id); ask.Answer.TrySetResult(null); }
            _ = Task.Run(() => _adapter.Stop(s.ThreadId));
        });
        _hub.On("Revoked", () => Revoked?.Invoke());
        _http = new HttpClient(handler?.Invoke() ?? new SocketsHttpHandler()) { Timeout = TimeSpan.FromMinutes(5) };
        // cowork_show: read the file (and a page's folder) in the thread's workspace and upload it with this runner's token
        _hub.On<CollectArtifact>("CollectArtifact", r => { _ = Task.Run(() => Collect(r)); });
        // the Workspace view: the server asks for the thread's changes against its branch base (the Changes canvas) and waits for the answer
        _hub.On<ReadWorkspaceChanges, WorkspaceChanges>(WorkspaceView.ReadChanges, ReadChanges);
        // and a tunnel to a dev server in the thread's workspace (the Preview canvas), one per connection
        _hub.On<OpenPreviewTunnel, PreviewTunnelOpened>(WorkspaceView.OpenPreviewTunnel, OpenTunnel);
        // and Preview's actions: read, click or take a picture of the page, in a headless browser here, where the dev server is
        _hub.On<PreviewAct, PreviewActed>(WorkspaceView.PreviewAct, ActOnPreview);
        // thread archive: the thread is archived, so its harness session ends and its worktree goes; the runner then says what became of it
        if (!_sandbox) _hub.On<EndThread>(ThreadEnd.EndThread, r => { _ = Task.Run(() => End(r)); });
        _hub.Reconnecting += e => { Log($"[{agent.Handle}] connection lost, reconnecting…"); return Task.CompletedTask; };
        _hub.Reconnected += _ => { Log($"[{agent.Handle}] reconnected"); return Task.CompletedTask; };
    }

    /// <summary>Connects, retrying with backoff until it works. Returns false if the server says the token is no longer valid.</summary>
    public async Task<bool> ConnectAsync(CancellationToken ct)
    {
        var delay = 1;
        while (!ct.IsCancellationRequested)
        {
            try { await _hub.StartAsync(ct); Log($"[{_agent.Handle}] connected to {_agent.Server}"); return true; }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.Unauthorized) { return false; }
            catch (OperationCanceledException) { return true; }
            catch (Exception e)
            {
                Log($"[{_agent.Handle}] can't reach {_agent.Server} ({e.Message}); trying again in {delay}s");
                try { await Task.Delay(TimeSpan.FromSeconds(delay), ct); } catch (OperationCanceledException) { }
                delay = Math.Min(delay * 2, 30);
            }
        }
        return true;
    }

    /// <summary>The adapter that runs this agent's harness sessions (for tests).</summary>
    internal AcpAdapter Adapter => _adapter;

    public Task Stream(StreamEvent e) => _hub.InvokeAsync("Stream", e);

    private async Task Collect(CollectArtifact r)
    {
        var ws = _adapter.WorkspaceOf(r.ThreadId);
        var (picked, error) = ws is null ? (null, "This runner has no workspace for the thread yet.") : ArtifactFiles.Pick(ws, r.Path);
        Log($"[{_agent.Handle}] thread {r.ThreadId}: cowork_show {r.Path}: {(picked is null ? error : $"{picked.Files.Count} file(s), {picked.Files.Sum(f => f.Size)} bytes")}");
        try { await ArtifactFiles.Upload(_http, _agent.Server, _agent.Token, r.ThreadId, r.RequestId, picked, error); }
        catch (Exception e) { Log($"[{_agent.Handle}] thread {r.ThreadId}: couldn't upload {r.Path}: {e.Message}"); }
    }

    private async Task End(EndThread r)
    {
        try
        {
            var ended = await _adapter.EndThread(r);
            await _hub.InvokeAsync(ThreadEnd.HarnessSessionEnded, ended);
        }
        // not answered: the server sends EndThread again when this runner next connects
        catch (Exception e) { Log($"[{_agent.Handle}] thread {r.ThreadId}: couldn't end the archived thread: {e.Message}"); }
    }

    private async Task<WorkspaceChanges> ReadChanges(ReadWorkspaceChanges r)
    {
        try { return await WorkspaceChangesReader.Read(await _adapter.FindWorkspace(r), r.BaseBranch); }
        catch (Exception e)
        {
            Log($"[{_agent.Handle}] thread {r.ThreadId}: couldn't read the workspace's changes: {e.Message}");
            return new WorkspaceChanges(null, null, [], 0, 0, 0, $"The runner couldn't read the workspace's changes: {e.Message}");
        }
    }

    private async Task<PreviewTunnelOpened> OpenTunnel(OpenPreviewTunnel r)
    {
        try
        {
            var ws = await _adapter.FindWorkspace(new ReadWorkspaceChanges(r.ThreadId, r.ProjectId, r.ThreadWorkspace, r.AgentFolder, null));
            var opened = await PreviewTunnel.Open(r, _agent.Server, _agent.Token, ws, _adapter.HarnessProcessOf(r.ThreadId), _sandbox, _handler, m => Log($"[{_agent.Handle}] {m}"));
            if (!opened.Ok) Log($"[{_agent.Handle}] thread {r.ThreadId}: no preview of localhost:{r.Port}: {opened.Problem}");
            return opened;
        }
        catch (Exception e) { return new PreviewTunnelOpened(false, $"The runner couldn't reach localhost:{r.Port}: {e.Message}"); }
    }

    private async Task<PreviewActed> ActOnPreview(PreviewAct r)
    {
        try
        {
            var ws = await _adapter.FindWorkspace(new ReadWorkspaceChanges(r.ThreadId, r.ProjectId, r.ThreadWorkspace, r.AgentFolder, null));
            var acted = await PreviewBrowser.Act(r, ws, _adapter.HarnessProcessOf(r.ThreadId), _sandbox, m => Log($"[{_agent.Handle}] {m}"), _host);
            Log($"[{_agent.Handle}] thread {r.ThreadId}: preview {r.Action} on localhost:{r.Port}{r.Path}: {(acted.Ok ? "done" : acted.Problem)}");
            return acted;
        }
        catch (Exception e) { return new PreviewActed(false, $"The runner couldn't {r.Action} localhost:{r.Port}: {e.Message}"); }
    }

    public async Task<Stream?> FetchFile(long threadId, string fileId)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _agent.Server.TrimEnd('/') + "/api/runner/files/" + Uri.EscapeDataString(fileId));
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _agent.Token);
        req.Headers.Add("X-Cowork-Thread", threadId.ToString());
        var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        if (!res.IsSuccessStatusCode) { res.Dispose(); return null; }
        return await res.Content.ReadAsStreamAsync();
    }

    public async Task<string?> AskPermission(PermissionRequestMsg r)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_asks) _asks[r.RequestId] = (r.ThreadId, tcs);
        await _hub.InvokeAsync("RequestPermission", r);
        return await tcs.Task;      // waits for the owner, as long as it takes
    }

    public async ValueTask DisposeAsync()
    {
        await _adapter.DisposeAsync();
        await _hub.DisposeAsync();
        if (_relay is not null) await _relay.DisposeAsync();
        _http.Dispose();
    }

    private sealed class Backoff : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext c) => TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, Math.Min(c.PreviousRetryCount, 5))));
    }
}
