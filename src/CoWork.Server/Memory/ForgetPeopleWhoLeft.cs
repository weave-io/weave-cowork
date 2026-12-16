using Dapper;

namespace CoWork.Server;

/// <summary>
/// Forget a person's memory (Agents; memory, slice 2), an automation: whenever a person leaves (PersonRemoved), every memory of theirs is
/// forgotten, as CoWork, and their texts are deleted; in this slice that includes what agents learned in their direct messages, which went to
/// their own memory. Its to-do list is "People who left, with memories": removed people who still have a memory that isn't forgotten, or a text.
/// Run when a PersonRemoved is stored, and at start, so a server that stopped in between catches up.
/// </summary>
public sealed class ForgetPeopleWhoLeft(Db db, IEventStore store, ILogger<ForgetPeopleWhoLeft> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromMinutes(5);
    readonly SemaphoreSlim _wake = new(0);

    /// <summary>The to-do list: people who left and still have memories or texts.</summary>
    public static List<long> ToDo(Db db)
    {
        using var c = db.Open();
        return c.Query<long>(@"SELECT m.id FROM members m WHERE m.kind='person' AND m.removed=1 AND (
            EXISTS (SELECT 1 FROM memories x WHERE x.layer='person' AND x.owner_id=m.id AND x.state<>'forgotten')
            OR EXISTS (SELECT 1 FROM memory_texts t WHERE t.person_id=m.id))").ToList();
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => e.Type == "PersonRemoved")) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                foreach (var person in ToDo(db))
                    log.LogInformation("forgot {Count} memories of person {Person}, who left", MemoryCommands.ForgetEverything(store, person, null), person);
            }
            catch (Exception e) { log.LogWarning(e, "couldn't forget the memory of people who left"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
