using System.Collections.Concurrent;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>
/// End harness sessions (Runners, thread archive slice 6; docs/architecture/event-model/thread-archive.html). An automation over archived threads
/// with a personal agent in them (<see cref="ToEnd"/>: ThreadArchived, whoever or whatever archived it, and no HarnessSessionEnded from that
/// agent's runner yet): it sends the agent's runner <see cref="EndThread"/> over the runner link, now or when the runner next connects, once per
/// connection. The runner ends the thread's harness session and removes its worktree, then answers; Record harness session ended
/// (<see cref="Ended"/>) turns that answer into HarnessSessionEnded in the thread's stream, after which it's never sent again. A runner from before
/// ignores EndThread and is asked again each time it connects. A team agent's thread isn't here: its sandbox's volume is deleted instead
/// (Sandboxes.RetireArchived). It wakes when a thread is archived and when a runner connects, and every few seconds besides.
/// </summary>
public sealed class EndHarnessSessions(Db db, IEventStore store, RunnerRegistry runners, IHubContext<RunnerHub> hub, ILogger<EndHarnessSessions> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(5);
    readonly SemaphoreSlim _wake = new(0);
    /// <summary>Which runner connection each (thread, agent) was sent EndThread on: sent again only on a new connection.</summary>
    readonly ConcurrentDictionary<(long Thread, long Agent), string> _sent = new();

    /// <summary>One personal agent's harness session in one archived thread, still to end.</summary>
    public sealed record SessionToEnd(long ThreadId, long AgentId);

    /// <summary>The automation's to-do: archived threads' personal agents whose runner hasn't said it ended the thread (HarnessSessionEnded). A
    /// removed agent has no runner left to ask.</summary>
    public IReadOnlyList<SessionToEnd> ToEnd()
    {
        using var c = db.Open();
        return c.Query<SessionToEnd>(@"SELECT ta.thread_id AS ThreadId, ta.agent_id AS AgentId FROM thread_agents ta
            JOIN threads t ON t.root_id=ta.thread_id JOIN agents a ON a.member_id=ta.agent_id JOIN members m ON m.id=ta.agent_id
            WHERE t.archived_at IS NOT NULL AND a.placement<>'pool' AND m.removed=0
              AND NOT EXISTS (SELECT 1 FROM events e WHERE e.stream_id='thread-'||ta.thread_id AND e.type='HarnessSessionEnded' AND json_extract(e.data,'$.agentId')=ta.agent_id)
            ORDER BY t.archived_at, ta.thread_id, ta.agent_id").ToList();
    }

    /// <summary>A runner connected: what waits for it goes now.</summary>
    public void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => e.Type == "ThreadArchived")) Wake(); });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try { await SendDue(); }
            catch (Exception e) { log.LogWarning(e, "couldn't end archived threads' harness sessions"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Sends EndThread for each session to end whose agent's runner is connected and hasn't been sent it on that connection.</summary>
    public async Task SendDue()
    {
        foreach (var s in ToEnd())
        {
            if (runners.ConnectionOf(s.AgentId) is not { } conn) continue;          // offline: when it next connects
            var key = (s.ThreadId, s.AgentId);
            if (_sent.TryGetValue(key, out var was) && was == conn) continue;
            if (Request(s) is not { } end) continue;
            _sent[key] = conn;
            try
            {
                await hub.Clients.Client(conn).SendAsync(ThreadEnd.EndThread, end);
                log.LogInformation("asked agent {AgentId}'s runner to end archived thread {ThreadId}", s.AgentId, s.ThreadId);
            }
            catch (Exception e) { _sent.TryRemove(key, out _); log.LogWarning(e, "couldn't send EndThread for thread {ThreadId} to agent {AgentId}'s runner", s.ThreadId, s.AgentId); }
        }
    }

    /// <summary>EndThread for a session: where the thread worked, as a delivery says it, so a restarted runner finds its worktree again; or, for
    /// a thread that continues this one, KeepWorkspace and no workspace at all. A runner from between EndThread and KeepWorkspace (16 December
    /// 2026, a couple of hours) ignores KeepWorkspace and removes the workspace it's given; given none, it removes nothing.</summary>
    EndThread? Request(SessionToEnd s)
    {
        using var c = db.Open();
        var agent = c.QueryFirstOrDefault<MemberRow>(Q.MemberSelect + " WHERE m.id=@id", new { id = s.AgentId });
        if (agent is null) return null;
        var (project, where) = Delivery.WorkspaceOf(new ReadContext(c), s.ThreadId, agent);
        return IsContinued(c, s.ThreadId)
            ? new EndThread(s.ThreadId, project, null, agent.AgentFolder, where?.BaseBranch, KeepWorkspace: true)
            : new EndThread(s.ThreadId, project, where, agent.AgentFolder, where?.BaseBranch);
    }

    /// <summary>Whether a thread that isn't archived continues this one (Continue in a new thread): it takes the archived thread's slug, so it
    /// works on the same branch, in the same worktree, which must stay. Only a runner that was away when the thread was archived hears of it
    /// this late.</summary>
    static bool IsContinued(Microsoft.Data.Sqlite.SqliteConnection c, long thread) =>
        c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM threads o JOIN threads t ON t.slug=o.slug AND t.root_id<>o.root_id
            WHERE o.root_id=@thread AND t.archived_at IS NULL", new { thread }) > 0;

    static readonly HashSet<string> Worktrees = [ThreadEnd.Removed, ThreadEnd.Kept, ThreadEnd.None];

    /// <summary>Record harness session ended: the agent's runner says it ended its harness session in an archived thread and what became of the
    /// thread's workspace. HarnessSessionEnded in thread-{id}, by the agent, once. False (refused) when the thread isn't archived or the agent
    /// isn't in it: a runner only answers EndThread.</summary>
    public bool Ended(long agentId, HarnessSessionEnded r)
    {
        var thread = r.ThreadId;
        var ok = false;
        store.Append(ctx =>
        {
            ok = ctx.Scalar<long?>("SELECT archived_at FROM threads WHERE root_id=@thread", new { thread }) is not null
                && ctx.Scalar<int>("SELECT COUNT(*) FROM thread_agents WHERE thread_id=@thread AND agent_id=@agentId", new { thread, agentId }) > 0;
            if (!ok || ctx.Scalar<int>("SELECT COUNT(*) FROM events WHERE stream_id=@s AND type='HarnessSessionEnded' AND json_extract(data,'$.agentId')=@agentId",
                    new { s = $"thread-{thread}", agentId }) > 0) return Array.Empty<NewEvent>();
            return new[] { new NewEvent($"thread-{thread}", "HarnessSessionEnded", new
            {
                threadId = thread, agentId,
                worktree = Worktrees.Contains(r.Worktree) ? r.Worktree : ThreadEnd.None,
                branch = Cap(r.Branch, 200), branchKept = r.BranchKept, reason = Cap(r.Reason, 500),
            }, agentId) };
        });
        if (ok) _sent.TryRemove((thread, agentId), out _);
        return ok;
    }

    static string? Cap(string? s, int max) => s is null || s.Length <= max ? s : s[..max];
}
