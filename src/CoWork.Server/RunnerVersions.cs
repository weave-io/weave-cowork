using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>A runner's or a pool's version beside the server's (Hosting, ideas/version-and-updates, decision 7): each says which build it is as it
/// connects (<see cref="RunnerVersion"/>), RunnerConnected, PoolConnected and SandboxConnected (a sandbox's runner) record it, and Where agents run and the agent's owner see it,
/// compared with the server's by the commit's date. A runner or pool from before says none: "doesn't say its version".</summary>
public static class RunnerVersions
{
    /// <summary>How a runner's build stands beside the server's: <c>same</c> (the same commit), <c>older</c> or <c>newer</c> (by the commit's date),
    /// <c>different</c> (another commit, and the dates don't tell), <c>unsaid</c> (it doesn't say its version), or null when the server knows
    /// no version of its own to compare with.</summary>
    public static string? Compare(BuildVersion server, string? commit, long? date)
    {
        if (commit is null) return "unsaid";
        if (server.Commit is null) return null;
        if (string.Equals(commit, server.Commit, StringComparison.OrdinalIgnoreCase)) return "same";
        var serverDate = server.Date?.ToUnixTimeMilliseconds();
        if (date is null || serverDate is null || date == serverDate) return "different";
        return date < serverDate ? "older" : "newer";
    }

    /// <summary>What a runner that answers workspace view <paramref name="workspaceView"/> can't do with this server, in words people read; null
    /// when it can do everything, or doesn't say (then nobody knows). Each version of the workspace view added one thing (<see cref="WorkspaceView"/>).</summary>
    /// <param name="inSandbox">A sandbox's runner: it's never sent EndThread (version 4; archiving deletes its volume), so version 3 does all it's asked.</param>
    public static string? Stops(int? workspaceView, bool inSandbox = false) => workspaceView switch
    {
        null => null,
        >= WorkspaceView.Version => null,
        3 when inSandbox => null,
        < 1 => "The Changes and Preview canvases need a newer runner.",
        1 => "The Preview canvas needs a newer runner.",
        2 => "Preview’s actions need a newer runner.",
        _ => "Removing archived threads’ worktrees needs a newer runner.",
    };

    /// <summary>The date of the first build whose runner puts <c>DeliverMessage.Memory</c> in a harness session's first prompt (memory, slice 1,
    /// #241, merged 16 Dec 2026 10:45:34 UTC). A runner that answers workspace view 4 or later was built after it.</summary>
    public static readonly DateTimeOffset MemorySince = new(2026, 12, 16, 10, 45, 34, TimeSpan.Zero);

    /// <summary>Whether a runner that said this version starts harness sessions with memory: one that answers workspace view 4 or later, or whose
    /// commit is from <see cref="MemorySince"/> on. One that says no version is from before versions, so before memory too.</summary>
    public static bool TakesMemory(string? commit, long? date, int? workspaceView) =>
        commit is not null && (workspaceView >= 4 || date >= MemorySince.ToUnixTimeMilliseconds());

    /// <summary>The version as RunnerConnected, PoolConnected and SandboxConnected record it: <c>{ commit, date (ms), workspaceView }</c>.</summary>
    public static object ForEvent(RunnerVersion v) => new { commit = v.Commit, date = v.Date?.ToUnixTimeMilliseconds(), workspaceView = v.WorkspaceViewVersion };

    /// <summary>The version a RunnerConnected, PoolConnected or SandboxConnected event recorded: all nulls for one from before, or from a runner that said none.</summary>
    public static (string? Commit, long? Date, int? WorkspaceView) FromEvent(StoredEvent e)
    {
        if (!e.Data.TryGetProperty("version", out var v) || v.ValueKind != JsonValueKind.Object) return (null, null, null);
        var commit = v.TryGetProperty("commit", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        long? date = v.TryGetProperty("date", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt64() : null;
        int? view = v.TryGetProperty("workspaceView", out var w) && w.ValueKind == JsonValueKind.Number ? w.GetInt32() : null;
        return (commit, date, view);
    }

    /// <summary>The line Where agents run and the agent's owner read: the runner's version, how it stands beside the server's, and what it stops.</summary>
    public static object Line(BuildVersion server, string? commit, long? date, int? workspaceView, bool inSandbox = false) => new
    {
        commit, shortCommit = commit is { Length: > 7 } s ? s[..7] : commit, date,
        compared = Compare(server, commit, date),
        stops = commit is null ? null : Stops(workspaceView, inSandbox),
    };

    /// <summary>The line for a personal agent's runner, from what it said when it last connected; null if it never connected.</summary>
    public static object? OfAgent(SqliteConnection c, BuildVersion server, long agentId)
    {
        var r = c.QueryFirstOrDefault<(long? LastSeen, string? Commit, long? Date, long? View)>(
            "SELECT last_seen, runner_commit, runner_commit_date, runner_workspace_view FROM agents WHERE member_id=@agentId", new { agentId });
        return r.LastSeen is null ? null : Line(server, r.Commit, r.Date, (int?)r.View);
    }

    /// <summary>The line for a sandbox's runner (its image's build), from what it said when it connected since the sandbox last started or resumed;
    /// null if it hasn't.</summary>
    public static object? OfSandbox(SqliteConnection c, BuildVersion server, long sandboxId)
    {
        var r = c.QueryFirstOrDefault<(long? ConnectedAt, string? Commit, long? Date, long? View)>(
            "SELECT runner_connected_at, runner_commit, runner_commit_date, runner_workspace_view FROM sandboxes WHERE id=@sandboxId", new { sandboxId });
        return r.ConnectedAt is null ? null : Line(server, r.Commit, r.Date, (int?)r.View, inSandbox: true);
    }

    /// <summary>The line for a pool, from what it said when it last connected; null if it never connected.</summary>
    public static object? OfPool(SqliteConnection c, BuildVersion server, long poolId)
    {
        var r = c.QueryFirstOrDefault<(long? LastSeen, string? Commit, long? Date)>("SELECT last_seen, runner_commit, runner_commit_date FROM pools WHERE id=@poolId", new { poolId });
        return r.LastSeen is null ? null : Line(server, r.Commit, r.Date, null);
    }
}
