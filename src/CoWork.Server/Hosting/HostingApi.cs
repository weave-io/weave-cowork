using System.Security.Claims;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Hosting's routes. The updater reports to <see cref="UpdaterProtocol.Route"/> with its own token (<see cref="UpdaterToken"/>), never with a
/// sign-in. Admins read Updates from the same address; Update trouble rides on the bootstrap, as the pools notice does, and the app hub says
/// <c>updates-changed</c> whenever a report records something.
/// </summary>
public static class HostingApi
{
    /// <summary>An update that started this long ago and never said how it ended isn't shown as running any more.</summary>
    public static readonly TimeSpan UpdatingAtMost = TimeSpan.FromHours(1);

    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);

    public static void Map(WebApplication app)
    {
        // Report update, Report what main has, Report how the updater is set up: the updater, with its token
        app.MapPost(UpdaterProtocol.Route, async (HttpContext ctx, UpdaterToken token, IEventStore store, Realtime rt, UpdateReport? report) =>
        {
            var h = ctx.Request.Headers.Authorization.ToString();
            if (!token.Is(h.StartsWith("Bearer ", StringComparison.Ordinal) ? h[7..] : null)) return Err(401, "Only the updater can report updates.");
            if (report is null) return Err(400, "Send a report.");
            var (recorded, error) = Hosting.Report(store, report);
            if (error is not null) return Err(400, error);
            if (recorded.Count > 0) await rt.ToAll("updates-changed");
            return Results.Ok(new { recorded = recorded.Select(e => e.Type) });
        });

        // Updates: admins only
        app.MapGet(UpdaterProtocol.Route, (HttpContext ctx, Db db, BuildVersion version) =>
        {
            using var c = db.Open();
            if (!Access.IsAdmin(c, long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!))) return Err(403, "Only admins can do that.");
            return Results.Ok(Updates(c, version, Db.Now()));
        }).RequireAuthorization();
    }

    sealed record HostingRow(string? VersionCommit, long? RunningSince, string? Updater, string? Machine, string? Follows, long? EveryMinutes,
        long? Automatic, string? TurnOnCommand, string? LogsCommand, long? Behind, long? Passed, string? Newest, long? MainSeenAt, long? FailingSince, long Tries);

    sealed record UpdateRow(long Id, string? FromCommit, string? ToCommit, string? Outcome, string? Step, string? Output, long? WentBack, long? Healthy,
        long? StartedAt, long? EndedAt, long? Took, long? StepNumber, long? StepOf, long? StepAt);

    static HostingRow? Row(SqliteConnection c) => c.QueryFirstOrDefault<HostingRow>(@"SELECT version_commit AS VersionCommit, running_since AS RunningSince,
        updater AS Updater, machine AS Machine, follows AS Follows, every_minutes AS EveryMinutes, automatic AS Automatic, turn_on_command AS TurnOnCommand,
        logs_command AS LogsCommand, behind AS Behind, passed AS Passed, newest AS Newest, main_seen_at AS MainSeenAt, failing_since AS FailingSince,
        tries AS Tries FROM hosting WHERE id=1");

    static object UpdateDto(UpdateRow u) => new
    {
        from = u.FromCommit, to = u.ToCommit, outcome = u.Outcome, step = u.Step, output = u.Output, wentBack = u.WentBack == 1,
        healthy = u.Healthy is { } h ? h == 1 : (bool?)null, startedAt = u.StartedAt, endedAt = u.EndedAt, took = u.Took,
    };

    /// <summary>
    /// The Updates view: which version runs and since when, the updater and when it last reported, the state (while an update runs, the step
    /// it's on, its number out of how many and since when), and the recent updates. The state
    /// is one of: <c>none</c> (no updater reports), <c>updating</c>, <c>failing</c>, <c>off</c> (automatic updates off), <c>behind</c> and
    /// <c>up-to-date</c>, in that order when several hold.
    /// </summary>
    public static object Updates(SqliteConnection c, BuildVersion version, long now)
    {
        var row = Row(c);
        var heard = c.ExecuteScalar<long?>("SELECT at FROM updater_heard WHERE id=1");
        var recent = c.Query<UpdateRow>(@"SELECT id AS Id, from_commit AS FromCommit, to_commit AS ToCommit, outcome AS Outcome, step AS Step, output AS Output,
            went_back AS WentBack, healthy AS Healthy, started_at AS StartedAt, ended_at AS EndedAt, took AS Took, step_number AS StepNumber, step_of AS StepOf,
            step_at AS StepAt FROM hosting_updates ORDER BY id DESC LIMIT 5").ToList();
        var total = c.ExecuteScalar<long>("SELECT COUNT(*) FROM hosting_updates");
        var running = recent.FirstOrDefault() is { Outcome: null, StartedAt: { } at } open && now - at < (long)UpdatingAtMost.TotalMilliseconds ? open : null;
        var lastFailed = recent.FirstOrDefault(u => u.Outcome == "failed");

        object state =
            heard is null && row?.Updater is null && total == 0 ? new { kind = "none" }
            : running is not null ? new
            {
                kind = "updating", to = running.ToCommit, step = running.Step, number = running.StepNumber, of = running.StepOf,
                stepAt = running.StepAt ?? running.StartedAt, startedAt = running.StartedAt,
            }
            : row is { Tries: > 0 } ? new { kind = "failing", since = row.FailingSince, tries = row.Tries, last = lastFailed is null ? null : UpdateDto(lastFailed) }
            : row?.Automatic == 0 ? new { kind = "off", behind = row.Behind, passed = row.Passed }
            : row is { Behind: > 0 } ? new { kind = "behind", behind = row.Behind, passed = row.Passed, newest = row.Newest }
            : new { kind = "up-to-date" };

        return new
        {
            version = Api.VersionDto(version),
            runningSince = row?.VersionCommit == version.Commit ? row?.RunningSince : null,
            updater = row?.Updater is null ? null : new
            {
                name = row.Updater, machine = row.Machine, follows = row.Follows, everyMinutes = row.EveryMinutes, automatic = row.Automatic == 1,
                turnOnCommand = row.TurnOnCommand, logsCommand = row.LogsCommand,
            },
            lastReport = heard,
            state,
            recent = recent.Where(u => u != running).Select(UpdateDto),
            earlier = Math.Max(0, total - recent.Count),
        };
    }

    /// <summary>Update trouble, for admins (null for everyone else, and while updates aren't failing): since when, which version the server is
    /// still on, and how many tries have failed. The bar across the app and the dot on the server menu.</summary>
    public static object? Trouble(SqliteConnection c, bool isAdmin, BuildVersion version)
    {
        if (!isAdmin) return null;
        var row = c.QueryFirstOrDefault<(long? Since, long Tries)>("SELECT failing_since, tries FROM hosting WHERE id=1");
        return row.Tries > 0 ? new { since = row.Since, tries = row.Tries, stillOn = Api.VersionDto(version) } : null;
    }
}
