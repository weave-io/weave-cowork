using Dapper;

namespace CoWork.Server;

/// <summary>
/// Suggest for Lumen Labs (Agents; memory, slice 4), an automation: whenever the same lesson is saved in two projects, it is suggested to the admins
/// for Lumen Labs' memory (<see cref="MemoryCommands.SuggestLearnedInTwoProjects"/>, MemorySuggested in memory-server). Its to-do list is "Lessons
/// learned in two projects": pairs of kept project memories in different projects that say the same (<see cref="MemoryText"/>, Weave Fleet's
/// word overlap), neither of them in a suggestion before (whatever came of it: an admin who chose "Keep in projects" isn't asked again) and not
/// already said by Lumen Labs' memory. Run when a project's memory changes, and at start, so a server that stopped in between catches up.
/// </summary>
public sealed class SuggestForLumenLabs(Db db, IEventStore store, ILogger<SuggestForLumenLabs> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromMinutes(5);
    readonly SemaphoreSlim _wake = new(0);

    /// <summary>The to-do list: each pair once, the older memory first.</summary>
    public static List<(string First, string Second)> ToDo(Db db)
    {
        using var c = db.Open();
        var server = c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@server", new { server = MemoryRules.Server }).ToList();
        var considered = server.SelectMany(m => m.TakesThePlaceOf()).ToHashSet();
        var known = server.Where(m => m.State is "kept" or "suggested").Select(m => m.Text).ToList();
        var lessons = c.Query<MemoryRow>("SELECT * FROM memories WHERE layer=@project AND state='kept' ORDER BY created_at", new { project = MemoryRules.Project })
            .Where(m => !considered.Contains(m.Id) && !known.Any(k => MemoryText.Similarity(k, m.Text) >= MemoryText.SameLesson)).ToList();
        var todo = new List<(string, string)>();
        var paired = new HashSet<string>();
        for (var i = 0; i < lessons.Count; i++)
            for (var j = i + 1; j < lessons.Count; j++)
            {
                var (a, b) = (lessons[i], lessons[j]);
                if (a.OwnerId == b.OwnerId || paired.Contains(a.Id) || paired.Contains(b.Id) || MemoryText.Similarity(a.Text, b.Text) < MemoryText.SameLesson) continue;
                todo.Add((a.Id, b.Id)); paired.Add(a.Id); paired.Add(b.Id);
            }
        return todo;
    }

    /// <summary>Works through the to-do list once: how many it suggested.</summary>
    public static int Run(Db db, IEventStore store) => ToDo(db).Count(p => MemoryCommands.SuggestLearnedInTwoProjects(store, p.First, p.Second));

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch =>
        {
            if (batch.Any(e => e.StreamId.StartsWith("memory-project-", StringComparison.Ordinal) && e.Type is "MemorySaved" or "MemoryEdited" or "MemoryKept" or "MemoryRestored" or "MemoryMoved"))
                try { _wake.Release(); } catch (SemaphoreFullException) { }
        });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try { if (Run(db, store) is > 0 and var n) log.LogInformation("suggested {Count} lessons learned in two projects for the server's memory", n); }
            catch (Exception e) { log.LogWarning(e, "couldn't suggest lessons learned in two projects"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
