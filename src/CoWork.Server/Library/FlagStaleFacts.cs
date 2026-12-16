using Dapper;

namespace CoWork.Server;

/// <summary>
/// Flag fact (docs/build/library.md, slice 6): a fact nobody has confirmed, corrected or replaced in <see cref="FlagStaleFacts.After"/> is
/// possibly out of date. Decided from Card sources (a fact still on a card that isn't withdrawn, not flagged yet, untouched since before
/// <paramref name="before"/>). <c>FactFlagged</c> (factId, cardId, projectId, untouchedSince) in <c>library-{project}</c>. A correction of the fact
/// takes the flag off (Card sources, the catalogue).
/// </summary>
public static class FactFlags
{
    public static IReadOnlyList<NewEvent> Flag(IDecisionContext d, long projectId, long before) =>
        d.Query<(string Fact, string Card, long Touched)>(@"SELECT f.fact_id, f.card_id, f.touched_at FROM library_facts f JOIN library_cards c ON c.card_id=f.card_id
                WHERE c.project_id=@projectId AND c.withdrawn=0 AND c.due IS NULL AND f.flagged=0 AND f.replaced_by IS NULL AND f.touched_at<=@before ORDER BY f.touched_at, f.fact_id", new { projectId, before })
            .Select(f => new NewEvent(Libraries.Stream(projectId), "FactFlagged", new { factId = f.Fact, cardId = f.Card, projectId, untouchedSince = f.Touched }))
            .ToList();
}

/// <summary>
/// Flag stale facts (Library's automation; docs/build/library.md, slice 6): every hour, and when the server starts, sends Flag fact for each
/// project with facts nobody has touched in six months, by the server's clock (<see cref="TimeProvider"/>). No model in it, and no role holder
/// needed: it flags whether the library is on or off, so a reader always knows a fact may be old.
/// </summary>
public sealed class FlagStaleFacts(Db db, IEventStore store, TimeProvider time, ILogger<FlagStaleFacts> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromHours(1);
    public const int After = 6;      // months

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try { FlagWhatIsStale(); }
            catch (Exception e) { log.LogWarning(e, "flag stale facts couldn't run"); }
            try { await Task.Delay(Every, time, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Flags every fact untouched for six months, one command per project. Returns how many it flagged.</summary>
    public int FlagWhatIsStale()
    {
        var before = time.GetUtcNow().AddMonths(-After).ToUnixTimeMilliseconds();
        List<long> projects;
        using (var c = db.Open())
            projects = c.Query<long>(@"SELECT DISTINCT c.project_id FROM library_facts f JOIN library_cards c ON c.card_id=f.card_id
                WHERE c.withdrawn=0 AND c.due IS NULL AND f.flagged=0 AND f.replaced_by IS NULL AND f.touched_at<=@before ORDER BY c.project_id", new { before }).ToList();
        return projects.Sum(p => store.Append(d => FactFlags.Flag(d, p, before)).Count);
    }
}
