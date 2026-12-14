using System.Text.RegularExpressions;
using CoWork.Contracts;

namespace CoWork.Server;

/// <summary>
/// Hosting's commands (ideas/version-and-updates, docs/architecture/event-model/version-and-updates.html). Every fact is in the stream
/// <see cref="Stream"/>. <b>Start server</b> is the server reporting on itself: ServerVersionChanged when it starts on a version the stream didn't
/// last record. The rest come from the updater (<see cref="UpdaterProtocol"/>): <b>Report how the updater is set up</b> (UpdaterSetUp) and
/// <b>Report what main has</b> (NewerVersionsSeen), each recorded only when it changed, so a check every few minutes doesn't fill the stream;
/// and <b>Report update</b> (UpdateStarted, UpdateStepReached as it goes, ServerUpdated, UpdateFailed). The server never updates itself, and names no git host.
/// </summary>
public static partial class Hosting
{
    public const string Stream = "hosting";
    /// <summary>The most of a failed step's output that is kept: its last lines, up to this many characters.</summary>
    public const int OutputChars = 4000;
    public const int OutputLines = 40;

    /// <summary>Start server: at start, ServerVersionChanged when this build's version isn't the one the stream last recorded. A build that
    /// knows no version records nothing.</summary>
    public static IReadOnlyList<StoredEvent> StartServer(IEventStore store, BuildVersion version) => store.Append(d =>
    {
        if (version.Commit is not { } to) return [];
        var from = d.Scalar<string?>("SELECT version_commit FROM hosting WHERE id=1");
        if (from == to) return [];
        return [new NewEvent(Stream, "ServerVersionChanged", new { from, to, date = version.Date?.ToUnixTimeMilliseconds() })];
    });

    /// <summary>One of the updater's reports, checked and decided. Returns what it recorded (often nothing: a report that changes nothing),
    /// or why it was refused.</summary>
    public static (IReadOnlyList<StoredEvent> Recorded, string? Error) Report(IEventStore store, UpdateReport r)
    {
        if (Check(r) is { } error) return ([], error);
        var recorded = store.Append(d =>
        {
            d.Execute("INSERT OR REPLACE INTO updater_heard(id, at) VALUES (1, @now)", new { now = Db.Now() });   // heard from, whatever it said
            return Decide(d, r);
        });
        return (recorded, null);
    }

    static IReadOnlyList<NewEvent> Decide(IDecisionContext d, UpdateReport r)
    {
        switch (r.Report)
        {
            case UpdaterProtocol.SetUp:
            {
                var setUp = new SetUpRow(Text(r.Updater, 100)!, Text(r.Machine, 100), Text(r.Follows, 64) ?? "main", r.EveryMinutes,
                    r.Automatic == true ? 1 : 0, Text(r.TurnOnCommand, 300), Text(r.LogsCommand, 300));
                var now = d.Query<SetUpRow>(@"SELECT updater AS Updater, machine AS Machine, follows AS Follows, every_minutes AS EveryMinutes,
                    automatic AS Automatic, turn_on_command AS TurnOnCommand, logs_command AS LogsCommand FROM hosting WHERE id=1 AND updater IS NOT NULL").FirstOrDefault();
                if (now == setUp) return [];
                return [new NewEvent(Stream, "UpdaterSetUp", new
                {
                    updater = setUp.Updater, machine = setUp.Machine, follows = setUp.Follows, everyMinutes = setUp.EveryMinutes, automatic = setUp.Automatic == 1,
                    turnOnCommand = setUp.TurnOnCommand, logsCommand = setUp.LogsCommand,
                })];
            }
            case UpdaterProtocol.Main:
            {
                var newest = Commit(r.Newest);
                var now = d.Query<(long? Behind, long? Passed, string? Newest)>("SELECT behind, passed, newest FROM hosting WHERE id=1").FirstOrDefault();
                if (now.Behind == r.Behind && now.Passed == r.Passed && now.Newest == newest) return [];
                return [new NewEvent(Stream, "NewerVersionsSeen", new { behind = r.Behind, passed = r.Passed, newest })];
            }
            case UpdaterProtocol.Started:
                return [new NewEvent(Stream, "UpdateStarted", new { from = Commit(r.From), to = Commit(r.To), step = Text(r.Step, 200) })];
            case UpdaterProtocol.Step:
            {
                var (to, step) = (Commit(r.To), Text(r.Step, 200));
                var now = d.Query<(string? Step, long? Number)>("SELECT step, step_number FROM hosting_updates WHERE outcome IS NULL AND to_commit=@to ORDER BY id DESC LIMIT 1",
                    new { to }).FirstOrDefault();
                if (now.Step == step && now.Number == r.Number) return [];        // the step it's on, said again
                return [new NewEvent(Stream, "UpdateStepReached", new { from = Commit(r.From), to, step, number = r.Number, of = r.Of })];
            }
            case UpdaterProtocol.Updated:
                return [new NewEvent(Stream, "ServerUpdated", new { from = Commit(r.From), to = Commit(r.To), took = r.Took })];
            default:
                return [new NewEvent(Stream, "UpdateFailed", new
                {
                    from = Commit(r.From), to = Commit(r.To), step = Text(r.Step, 200), output = LastLines(r.Output),
                    wentBack = r.WentBack == true, healthy = r.Healthy,
                })];
        }
    }

    /// <summary>Why a report can't be recorded, or null.</summary>
    static string? Check(UpdateReport r)
    {
        switch (r.Report)
        {
            case UpdaterProtocol.SetUp:
                if (string.IsNullOrWhiteSpace(r.Updater)) return "Say which updater this is (updater).";
                if (r.Automatic is null) return "Say whether it updates by itself (automatic).";
                if (r.EveryMinutes is < 1) return "everyMinutes is at least 1.";
                return null;
            case UpdaterProtocol.Main:
                if (r.Behind is not >= 0 || r.Passed is not >= 0) return "Say how many commits the server is behind (behind) and how many of them passed their checks (passed).";
                if (r.Passed > r.Behind) return "passed can't be more than behind.";
                return BadCommit(r.Newest, "newest");
            case UpdaterProtocol.Step:
                if (string.IsNullOrWhiteSpace(r.Step)) return "Say which step it reached (step).";
                if (r.Number is null != r.Of is null) return "Say both the step's number and how many steps there are (number, of), or neither.";
                if (r.Number < 1 || r.Number > r.Of) return "number is from 1 to of.";
                return CheckUpdate(r);
            case UpdaterProtocol.Started or UpdaterProtocol.Updated or UpdaterProtocol.Failed:
                return CheckUpdate(r);
            default:
                return $"report is one of {UpdaterProtocol.SetUp}, {UpdaterProtocol.Main}, {UpdaterProtocol.Started}, {UpdaterProtocol.Step}, {UpdaterProtocol.Updated} or {UpdaterProtocol.Failed}.";
        }
    }

    /// <summary>What every report about one update needs: the version it updates to, and commit ids that are commit ids.</summary>
    static string? CheckUpdate(UpdateReport r)
    {
        if (string.IsNullOrWhiteSpace(r.To)) return "Say which version it updates to (to).";
        if (r.Took is < 0) return "took is in seconds, from 0.";
        return BadCommit(r.To, "to") ?? BadCommit(r.From, "from");
    }

    static string? BadCommit(string? s, string field) => s is null || CommitId().IsMatch(s.Trim()) ? null : $"{field} is a commit id.";
    static string? Commit(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().ToLowerInvariant();
    static string? Text(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : s.Trim();

    /// <summary>The end of a step's output: its last <see cref="OutputLines"/> lines, at most <see cref="OutputChars"/> characters.</summary>
    public static string? LastLines(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var lines = output.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        var tail = string.Join('\n', lines.Skip(Math.Max(0, lines.Length - OutputLines)));
        return tail.Length > OutputChars ? tail[^OutputChars..] : tail;
    }

    sealed record SetUpRow(string Updater, string? Machine, string? Follows, long? EveryMinutes, long Automatic, string? TurnOnCommand, string? LogsCommand);

    [GeneratedRegex("^[0-9a-fA-F]{7,64}$")]
    private static partial Regex CommitId();
}
