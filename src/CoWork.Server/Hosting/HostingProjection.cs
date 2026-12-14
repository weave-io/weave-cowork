namespace CoWork.Server;

/// <summary>
/// Hosting's events into what Updates and Update trouble read (<c>hosting</c>, one row; <c>hosting_updates</c>, one row per update). Inline, so
/// the bar shows as soon as the updater has reported.
/// </summary>
public sealed class HostingProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        if (e.StreamId != Hosting.Stream) return;
        x.Execute("INSERT OR IGNORE INTO hosting(id) VALUES (1)");
        switch (e.Type)
        {
            case "ServerVersionChanged":            // a new version runs: failures before it were about the one it replaced
                x.Execute("UPDATE hosting SET version_commit=@to, version_date=@date, running_since=@at, failing_since=NULL, tries=0 WHERE id=1",
                    new { to = e.Str("to"), date = e.LongOrNull("date"), at = e.OccurredAt });
                break;
            case "UpdaterSetUp":
                x.Execute(@"UPDATE hosting SET updater=@updater, machine=@machine, follows=@follows, every_minutes=@every, automatic=@automatic,
                    turn_on_command=@turnOn, logs_command=@logs WHERE id=1",
                    new { updater = e.Str("updater"), machine = e.Str("machine"), follows = e.Str("follows"), every = e.LongOrNull("everyMinutes"),
                        automatic = e.Bool("automatic") ? 1 : 0, turnOn = e.Str("turnOnCommand"), logs = e.Str("logsCommand") });
                break;
            case "NewerVersionsSeen":
                x.Execute("UPDATE hosting SET behind=@behind, passed=@passed, newest=@newest, main_seen_at=@at WHERE id=1",
                    new { behind = e.LongOrNull("behind"), passed = e.LongOrNull("passed"), newest = e.Str("newest"), at = e.OccurredAt });
                break;
            case "UpdateStarted":
                if (x.Scalar<long?>("SELECT id FROM hosting_updates WHERE outcome IS NULL AND to_commit=@to ORDER BY id DESC LIMIT 1", new { to = e.Str("to") }) is { } same)
                {
                    x.Execute("UPDATE hosting_updates SET step=COALESCE(@step, step) WHERE id=@same", new { same, step = e.Str("step") });   // the same update, said again
                    break;
                }
                x.Execute("UPDATE hosting_updates SET outcome='unfinished' WHERE outcome IS NULL");          // one that never said how it ended
                x.Execute("INSERT INTO hosting_updates(id, from_commit, to_commit, step, started_at) VALUES (@id, @from, @to, @step, @at)",
                    new { id = e.Position, from = e.Str("from"), to = e.Str("to"), step = e.Str("step"), at = e.OccurredAt });
                break;
            case "ServerUpdated":
                End(x, e, "updated", new { took = e.LongOrNull("took") }, "took=@took");
                x.Execute("UPDATE hosting SET failing_since=NULL, tries=0 WHERE id=1");
                break;
            case "UpdateFailed":
                End(x, e, "failed", new { step = e.Str("step"), output = e.Str("output"), wentBack = e.Bool("wentBack") ? 1 : 0, healthy = Healthy(e) },
                    "step=COALESCE(@step, step), output=@output, went_back=@wentBack, healthy=@healthy");
                x.Execute("UPDATE hosting SET failing_since=COALESCE(failing_since, @at), tries=tries+1 WHERE id=1", new { at = e.OccurredAt });
                break;
        }
    }

    static long? Healthy(StoredEvent e) => e.Data.TryGetProperty("healthy", out var h) && h.ValueKind is System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False
        ? (h.GetBoolean() ? 1 : 0) : null;

    /// <summary>Ends the update to that version that is still running, or records one whose start isn't in the stream (going back restored a
    /// database from before it).</summary>
    static void End(ProjectionContext x, StoredEvent e, string outcome, object fields, string set)
    {
        var open = x.Scalar<long?>("SELECT id FROM hosting_updates WHERE outcome IS NULL AND to_commit=@to ORDER BY id DESC LIMIT 1", new { to = e.Str("to") });
        var id = open ?? e.Position;
        if (open is null)
            x.Execute("INSERT INTO hosting_updates(id, from_commit, to_commit) VALUES (@id, @from, @to)", new { id, from = e.Str("from"), to = e.Str("to") });
        var args = new Dapper.DynamicParameters(fields);
        args.AddDynamicParams(new { id, outcome, at = e.OccurredAt });
        x.Execute($"UPDATE hosting_updates SET outcome=@outcome, ended_at=@at, {set} WHERE id=@id", args);
    }
}
