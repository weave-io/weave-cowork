using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Memory's knobs (Agents; memory, slice 4; mockups/cowork/memory.html, step 13). The server's, for admins: memory on, paused (kept, not used or
/// saved) or off (everything forgotten), the layers in use (turning one off forgets it), the budget per harness session and how long a learned
/// memory lasts. A project's, for its leads: agents' memories straight away with Undo, as suggestions a lead keeps, or not saved; who may edit or
/// forget. An agent's, for whoever answers for it: which layers it starts with, and whether it may save. A person's own switches are Memory ›
/// Yours (slice 2). Privacy is not a knob: nothing here reads, counts or shows anyone's memories, and turning a layer off deletes its texts.
/// </summary>
public static class MemoryPolicy
{
    public const string On = "on", Paused = "paused", Off = "off";
    public const string Doubling = "doubling", TwentyEight = "28", Forever = "forever";
    public const string SaveNow = "now", SaveSuggest = "suggest", SaveOff = "off";
    public const string Anyone = "anyone", Leads = "leads";
    public static readonly string[] Layers = [MemoryRules.Server, MemoryRules.Project, MemoryRules.Channel, MemoryRules.Agent, MemoryRules.Person];
    public static readonly int[] Budgets = [1000, 2000, 4000];

    public sealed record Server(string Mode, string[] LayersOff, int Budget, string Lifetime)
    {
        public bool InUse(string layer) => Mode == On && !LayersOff.Contains(layer);
    }
    public sealed record Project(string Saves, string Edit);
    public sealed record Agent(string[] StartsOff, bool MaySave);

    public static readonly Server ServerDefaults = new(On, [], MemoryRules.Budget, Doubling);
    public static readonly Project ProjectDefaults = new(SaveNow, Anyone);
    public static readonly Agent AgentDefaults = new([], true);

    public static Server ForServer(Func<string, object, IEnumerable<(string Mode, string LayersOff, long Budget, string Lifetime)>> q) =>
        q("SELECT mode, layers_off, budget, lifetime FROM memory_server_settings WHERE id=0", new { }).Select(r => new Server(r.Mode, JsonSerializer.Deserialize<string[]>(r.LayersOff) ?? [], (int)r.Budget, r.Lifetime))
            .FirstOrDefault() ?? ServerDefaults;
    public static Server ForServer(IDecisionContext ctx) => ForServer((sql, a) => ctx.Query<(string, string, long, string)>(sql, a));
    public static Server ForServer(SqliteConnection c) => ForServer((sql, a) => c.Query<(string, string, long, string)>(sql, a));

    public static Project ForProject(Func<string, object, IEnumerable<(string Saves, string Edit)>> q, long projectId) =>
        q("SELECT saves, edit FROM memory_project_settings WHERE project_id=@projectId", new { projectId }).Select(r => new Project(r.Saves, r.Edit)).FirstOrDefault() ?? ProjectDefaults;
    public static Project ForProject(IDecisionContext ctx, long projectId) => ForProject((sql, a) => ctx.Query<(string, string)>(sql, a), projectId);
    public static Project ForProject(SqliteConnection c, long projectId) => ForProject((sql, a) => c.Query<(string, string)>(sql, a), projectId);

    public static Agent ForAgent(Func<string, object, IEnumerable<(string StartsOff, long MaySave)>> q, long agentId) =>
        q("SELECT starts_off, may_save FROM memory_agent_settings WHERE agent_id=@agentId", new { agentId }).Select(r => new Agent(JsonSerializer.Deserialize<string[]>(r.StartsOff) ?? [], r.MaySave == 1)).FirstOrDefault() ?? AgentDefaults;
    public static Agent ForAgent(IDecisionContext ctx, long agentId) => ForAgent((sql, a) => ctx.Query<(string, long)>(sql, a), agentId);
    public static Agent ForAgent(SqliteConnection c, long agentId) => ForAgent((sql, a) => c.Query<(string, long)>(sql, a), agentId);

    /// <summary>How many days of use a learned memory lasts under the server's knob: what it was saved with (7, doubling when learned again, up
    /// to 56), 28 whatever it had, or none (until forgotten). A told one never expires.</summary>
    public static int? Lifetime(string lifetime, string kind, int? saved) => kind != MemoryRules.Learned ? null : lifetime switch
    {
        TwentyEight => 28,
        Forever => null,
        _ => saved,
    };

    /// <summary>Why memory can't be saved in a layer now (paused, off, the layer turned off), or null.</summary>
    public static string? NotSaved(Server s, string layer, string layerName) =>
        s.Mode == Paused ? "Memory is paused on this server: what's kept stays, but nothing new is saved. Nothing was saved."
        : s.Mode == Off ? "Memory is off on this server. Nothing was saved."
        : s.LayersOff.Contains(layer) ? $"{Capitalised(layerName)} is turned off on this server. Nothing was saved." : null;

    static string Capitalised(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    /// <summary>
    /// The server's knobs, by an admin (MemoryServerSettingsChanged). Turning memory off, or a layer off, forgets everything in it, as the admin:
    /// MemoryForgotten for each memory that isn't forgotten yet, and every text kept apart deleted (secure delete), so nothing of a person's or a
    /// channel's memory is left for anyone to read, admins included. How many were forgotten is never said.
    /// </summary>
    public static string? SetServer(IEventStore store, long by, string? mode, string[]? layersOff, int? budget, string? lifetime)
    {
        if (mode is not (On or Paused or Off)) return "Choose on, paused or off.";
        layersOff = (layersOff ?? []).Distinct().ToArray();
        if (layersOff.Any(l => !Layers.Contains(l))) return "Those aren't memory's layers.";
        if (budget is not { } b || !Budgets.Contains(b)) return "Choose a budget of 1,000, 2,000 or 4,000 tokens.";
        if (lifetime is not (Doubling or TwentyEight or Forever)) return "Choose how long a learned memory lasts.";
        store.Append(ctx =>
        {
            var was = ForServer(ctx);
            var forget = mode == Off && was.Mode != Off ? Layers : layersOff.Except(was.LayersOff).ToArray();
            var events = new List<NewEvent>();
            if (forget.Length > 0)
            {
                var rows = ctx.Query<MemoryRow>("SELECT * FROM memories WHERE layer IN @forget AND state<>'forgotten'", new { forget }).ToList();
                var apart = ctx.Query<string>("SELECT t.memory_id FROM memory_texts t JOIN memories m ON m.id=t.memory_id WHERE m.layer IN @forget", new { forget }).ToHashSet();
                ctx.Execute("PRAGMA secure_delete=ON");
                ctx.Execute("DELETE FROM memory_texts WHERE memory_id IN (SELECT id FROM memories WHERE layer IN @forget)", new { forget });
                events.AddRange(rows.Select(m => new NewEvent(MemoryRules.Stream(m.Layer, m.OwnerId), "MemoryForgotten",
                    new { memoryId = m.Id, layer = m.Layer, ownerId = m.OwnerId, textDeleted = apart.Contains(m.Id) ? true : (bool?)null, turnedOff = true }, by)));
            }
            events.Add(new NewEvent(MemoryRules.Stream(MemoryRules.Server, 0), "MemoryServerSettingsChanged", new { layer = MemoryRules.Server, ownerId = 0L, mode, layersOff, budget, lifetime }, by));
            return events;
        });
        return null;
    }

    /// <summary>A project's knobs, by a lead (MemoryProjectSettingsChanged).</summary>
    public static string? SetProject(IEventStore store, long by, long projectId, string? saves, string? edit)
    {
        if (saves is not (SaveNow or SaveSuggest or SaveOff)) return "Choose straight away, as suggestions or not saved.";
        if (edit is not (Anyone or Leads)) return "Choose anyone in the project or leads only.";
        store.Append([new NewEvent(MemoryRules.Stream(MemoryRules.Project, projectId), "MemoryProjectSettingsChanged", new { layer = MemoryRules.Project, ownerId = projectId, projectId, saves, edit }, by)]);
        return null;
    }

    /// <summary>An agent's knobs, by whoever answers for it (MemoryAgentSettingsChanged).</summary>
    public static string? SetAgent(IEventStore store, long by, long agentId, string[]? startsOff, bool? maySave)
    {
        startsOff = (startsOff ?? []).Distinct().ToArray();
        if (startsOff.Any(l => !Layers.Contains(l))) return "Those aren't memory's layers.";
        if (maySave is null) return "Say whether it may save what it learns.";
        store.Append([new NewEvent(MemoryRules.Stream(MemoryRules.Agent, agentId), "MemoryAgentSettingsChanged", new { layer = MemoryRules.Agent, ownerId = agentId, agentId, startsOff, maySave }, by)]);
        return null;
    }
}
