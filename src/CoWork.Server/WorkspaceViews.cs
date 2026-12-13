using System.Collections.Concurrent;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>What the server learnt from a runner about a thread's workspace: its changes (or null and why not), when it learnt them, and, when the
/// runner can't be asked now, who the canvas is waiting for ("researcher's runner", "pool-01") with the last answer it had.</summary>
public sealed record WorkspaceChangesAnswer(WorkspaceChanges? Changes, long? At, string? WaitingFor, string? Problem);

/// <summary>
/// The server's side of the runner's Workspace view (docs/architecture/model/contexts/runners.c4): it asks the runner that serves an agent in a
/// thread (a personal agent's runner, or the runner in the thread's sandbox) about the thread's workspace, over the runner hub
/// (<see cref="WorkspaceView"/>). The answers are live, not facts: nothing is recorded. The last answer per thread and agent is kept in memory, so
/// people looking at the same canvas share one question to the runner, and it's shown (as of when it was learnt) while the runner is away.
/// It's asked again when someone looks and the agent has worked in the thread since (a tool call finished, its turn ended: the events in the
/// thread's stream), or when it's older than <see cref="MaxAge"/> (someone may have edited the workspace by hand).
/// </summary>
public sealed class WorkspaceViews
{
    public static TimeSpan AskTimeout = TimeSpan.FromSeconds(25);
    public static TimeSpan MaxAge = TimeSpan.FromSeconds(30);

    private readonly Db _db;
    private readonly RunnerRegistry _runners;
    private readonly SandboxRegistry _sandboxes;
    private readonly PoolRegistry _pools;
    private readonly IHubContext<RunnerHub> _hub;
    private readonly ILogger<WorkspaceViews> _log;
    private readonly ConcurrentDictionary<(long Thread, long Agent), Known> _known = new();
    private readonly ConcurrentDictionary<(long Thread, long Agent), Task<WorkspaceChangesAnswer>> _asking = new();

    private sealed record Known(WorkspaceChanges Changes, long At, bool Dirty);

    public WorkspaceViews(Db db, RunnerRegistry runners, SandboxRegistry sandboxes, PoolRegistry pools, IHubContext<RunnerHub> hub, ILogger<WorkspaceViews> log)
    {
        _db = db; _runners = runners; _sandboxes = sandboxes; _pools = pools; _hub = hub; _log = log;
    }

    /// <summary>The agent worked in the thread (or its workspace was made): what's known about its workspace is out of date.</summary>
    public void Touched(long threadId, long agentId)
    {
        if (_known.TryGetValue((threadId, agentId), out var k)) _known[(threadId, agentId)] = k with { Dirty = true };
    }

    /// <summary>The changes in <paramref name="agentId"/>'s workspace in a thread, asked of its runner unless what's known is fresh. Callers that
    /// arrive while it's being asked share the answer.</summary>
    public Task<WorkspaceChangesAnswer> Changes(long threadId, long agentId)
    {
        var key = (threadId, agentId);
        // what's known is shared while it's fresh and its runner is still there; with the runner gone, the answer says who it's waiting for
        if (Connected(threadId, agentId) && _known.TryGetValue(key, out var k) && !k.Dirty && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - k.At < MaxAge.TotalMilliseconds)
            return Task.FromResult(new WorkspaceChangesAnswer(k.Changes, k.At, null, k.Changes.Problem));
        var mine = new TaskCompletionSource<WorkspaceChangesAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        var asking = _asking.GetOrAdd(key, mine.Task);
        if (asking != mine.Task) return asking;
        _ = Ask();
        return mine.Task;

        async Task Ask()
        {
            try { mine.SetResult(await AskForChanges(threadId, agentId)); }
            catch (Exception e) { mine.SetException(e); }
            finally { _asking.TryRemove(new KeyValuePair<(long, long), Task<WorkspaceChangesAnswer>>(key, mine.Task)); }
        }
    }

    /// <summary>Where an agent's workspace in a thread is and who can be asked about it: the runner's connection (null while it's away), who a
    /// canvas waits for meanwhile, and the request that finds the workspace (as a delivery does). Null when the agent is gone.</summary>
    public sealed record Where(string? Connection, string WaitingFor, ReadWorkspaceChanges Workspace);

    public Where? Locate(long threadId, long agentId)
    {
        using var c = _db.Open();
        var agent = c.QueryFirstOrDefault<MemberRow>(Q.MemberSelect + " WHERE m.id=@agentId", new { agentId });
        if (agent is null || agent.Removed) return null;
        var conn = agent.IsTeamAgent ? _sandboxes.ConnectionOf(agentId, threadId) : _runners.ConnectionOf(agentId);
        var (project, where) = Dispatcher.WorkspaceOf(new ReadOnlyDecision(c), threadId, agent, forPool: agent.IsTeamAgent);
        return new Where(conn, WaitingWords(c, agent, threadId), new ReadWorkspaceChanges(threadId, project, where, agent.AgentFolder, where?.BaseBranch));
    }

    /// <summary>Whether the runner serving the agent in the thread is connected now.</summary>
    public bool Connected(long threadId, long agentId) => _runners.IsOnline(agentId) || _sandboxes.Get(agentId, threadId) is not null;

    private async Task<WorkspaceChangesAnswer> AskForChanges(long threadId, long agentId)
    {
        if (Locate(threadId, agentId) is not { } where) return new(null, null, null, "That agent is no longer on this server.");
        var (conn, waiting, request) = (where.Connection, where.WaitingFor, where.Workspace);
        _known.TryGetValue((threadId, agentId), out var last);
        if (conn is null) return new(last?.Changes, last?.At, waiting, null);
        try
        {
            using var cts = new CancellationTokenSource(AskTimeout);
            var changes = await _hub.Clients.Client(conn).InvokeAsync<WorkspaceChanges>(WorkspaceView.ReadChanges, request, cts.Token);
            var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _known[(threadId, agentId)] = new Known(changes, at, Dirty: false);
            return new(changes, at, null, changes.Problem);
        }
        catch (OperationCanceledException)
        {
            return new(last?.Changes, last?.At, null, $"The runner didn't answer within {AskTimeout.TotalSeconds:0} seconds. Try again.");
        }
        catch (Exception e)
        {
            // a runner from before the Workspace view has no handler for it: the call fails at once
            _log.LogInformation("couldn't read agent {AgentId}'s workspace in thread {ThreadId}: {Message}", agentId, threadId, e.Message);
            return new(last?.Changes, last?.At, null, "This agent's runner can't show its workspace's changes: it's older than this server. Update cowork-runner on its machine.");
        }
    }

    /// <summary>Who a workspace canvas waits for while the runner can't be asked, in the words a thread uses: a personal agent's runner, a team
    /// agent's pool when it's offline, else its sandbox, which starts again when someone writes in the thread.</summary>
    internal string WaitingWords(SqliteConnection c, MemberRow agent, long threadId)
    {
        if (!agent.IsTeamAgent) return $"{agent.Handle}'s runner";
        var pool = c.QueryFirstOrDefault<(long Id, string Name)?>(
            "SELECT p.id, p.name FROM sandboxes s JOIN pools p ON p.id=s.pool_id WHERE s.thread_id=@threadId AND s.agent_id=@a ORDER BY s.id DESC LIMIT 1", new { threadId, a = agent.Id });
        return pool is { } p && !_pools.IsOnline(p.Id) ? p.Name : $"{agent.Handle}'s sandbox";
    }

    /// <summary>A decision context that only reads, for the rules that decisions use (where a thread works) when nothing is being decided.</summary>
    private sealed class ReadOnlyDecision(SqliteConnection c) : IDecisionContext
    {
        public long NextId(string table) => throw new InvalidOperationException("Reading only.");
        public T? Scalar<T>(string sql, object? args = null) => c.ExecuteScalar<T>(sql, args);
        public IReadOnlyList<T> Query<T>(string sql, object? args = null) => c.Query<T>(sql, args).ToList();
        public int Execute(string sql, object? args = null) => throw new InvalidOperationException("Reading only.");
    }
}
