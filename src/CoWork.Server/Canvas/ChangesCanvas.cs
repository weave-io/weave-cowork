using System.Text;
using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server;

/// <summary>A built-in kind whose canvas shows one agent's workspace in a thread (Changes, Preview). Only an agent working in the thread opens
/// one: Open canvas stamps the agent into the input (<see cref="AgentField"/>, which is also part of the canvas's key), so each agent's workspace
/// has its own canvas, and asks the kind for a title from the thread's branch.</summary>
public interface IWorkspaceCanvasKind : ICanvasKind
{
    public const string AgentField = "agent";
    /// <summary>The input as recorded: the opener's input with the agent in it (and whatever else the kind's key needs).</summary>
    JsonObject Stamp(JsonObject input, long agentId) { input[AgentField] = agentId; return input; }
    /// <summary>The title a canvas gets when the opener gives none, from what it opened with and the thread's branch (null before it has one).</summary>
    string TitleFor(JsonNode input, string? branch);
}

/// <summary>A kind whose body is live: asked of the runner when someone looks, not kept as state in versions (<see cref="ChangesCanvas"/>).
/// What it reads out to an agent is asked live too.</summary>
public interface ILiveCanvasKind : ICanvasKind
{
    Task<string> ReadLive(CanvasRow canvas, CancellationToken ct = default);
}

/// <summary>
/// The built-in Changes kind (pluggable canvas, slice 4): the diff of an agent's workspace in a thread against its branch base, from the runner
/// (the Workspace view, <see cref="WorkspaceViews"/>). Opening it is Open canvas like any kind (CanvasOpened, in canvas-{id}). It has no state and
/// so no versions past the first: its body is live, asked of the runner when someone looks (GET /api/canvases/{id}/changes) and again after the
/// agent works in the thread, when browsers showing it are told to look again (canvas-live). While the runner can't be asked, the canvas says
/// who it's waiting for, with the last answer the server had.
/// </summary>
public sealed class ChangesCanvas(WorkspaceViews views) : IWorkspaceCanvasKind, ILiveCanvasKind
{
    public const string Id = "changes";

    public CanvasKindDeclaration Declaration { get; } = new(
        Id, "Changes",
        "Your workspace's changes in this thread against its branch's base: commits on the branch, edits not committed yet and new files, as a " +
        "diff people read beside the thread while you work. It's live: open it once (input {}) and it follows your workspace, nothing to write. " +
        "Reading it gives the files changed and their counts.",
        CanvasKindDeclaration.BuiltIn,
        new JsonObject { ["type"] = "object", ["properties"] = new JsonObject() },
        StateSchema: null, Actions: [], Viewers: [],
        Key: "/" + IWorkspaceCanvasKind.AgentField,
        Summary: "The thread workspace's diff against its branch, from the runner");

    public CanvasCheck CheckInput(JsonNode? input) =>
        input is null or JsonObject ? CanvasCheck.Fine : CanvasCheck.Refused("Changes opens with an empty input: {}.");

    public CanvasCheck CheckState(JsonNode? state) =>
        state is null ? CanvasCheck.Fine : CanvasCheck.Refused("Changes has no state: it shows your workspace as it is.");

    public Task<CanvasOutcome> Act(CanvasAct act, CancellationToken ct = default) =>
        Task.FromResult(new CanvasOutcome(false, $"Changes has no actions, so it can't {act.Action}."));

    public string TitleFor(JsonNode input, string? branch) => branch ?? "Changes";

    public string Read(CanvasReading canvas) => $"\"{canvas.Title}\": the workspace's changes, live from its runner.";

    public async Task<string> ReadLive(CanvasRow canvas, CancellationToken ct = default)
    {
        var answer = await views.Changes(canvas.ThreadId, canvas.OpenedBy);
        return Describe(answer);
    }

    /// <summary>The changes in words for an agent: the branch against its base, the totals, and one line per file (at most 60).</summary>
    public static string Describe(WorkspaceChangesAnswer answer)
    {
        var sb = new StringBuilder();
        if (answer.WaitingFor is not null)
            sb.Append($"Waiting for {answer.WaitingFor}: the changes can't be read now.").Append(answer.Changes is null ? "\n" : $" As last read, {Ago(answer.At)}:\n");
        else if (answer.Problem is not null && answer.Changes is not { Files.Length: > 0 }) return answer.Problem;
        if (answer.Changes is not { } c) return sb.ToString().TrimEnd();
        var where = c.Branch is null ? "The workspace" : $"{c.Branch}";
        var files = c.Files.Length + c.MoreFiles;
        if (files == 0) return sb.Append($"{where} has no changes against {c.Base}.").ToString();
        sb.Append($"{where} against {c.Base}: {files} {(files == 1 ? "file" : "files")} changed, +{c.Added} −{c.Removed} (commits on the branch, edits not committed yet and new files).\n");
        foreach (var f in c.Files.Take(60))
            sb.Append($"- {f.Path}{(f.OldPath is null ? "" : $" (renamed from {f.OldPath})")}{f.Status switch { "added" => " (new)", "deleted" => " (deleted)", _ => "" }}" +
                $"{(f.Binary ? ", binary" : $" +{f.Added} −{f.Removed}")}\n");
        if (files > 60) sb.Append($"- and {files - 60} more\n");
        return sb.ToString().TrimEnd();
    }

    static string Ago(long? at) => at is null ? "earlier" : DateTimeOffset.FromUnixTimeMilliseconds(at.Value).ToString("yyyy-MM-dd HH:mm 'UTC'");
}

/// <summary>
/// Keeps workspace canvases live (an automation in the event model's terms): whenever an agent's tool call finishes, its turn ends or its
/// workspace is made in a thread (ToolCallFinished, TurnEnded, ThreadWorkspaceReady in thread-{id}), what's known about that workspace is out of
/// date, and browsers that see the thread's open workspace canvases of that agent are told to look again (the live line's canvas-live). It
/// records nothing: a workspace canvas has no versions to add.
/// </summary>
public sealed class WorkspaceCanvasesLive
{
    public WorkspaceCanvasesLive(IEventStore store, WorkspaceViews views, Db db, Realtime rt, ILogger<WorkspaceCanvasesLive> log)
    {
        store.Subscribe(batch =>
        {
            var touched = batch.Where(e => e.Type is "ToolCallFinished" or "TurnEnded" or "ThreadWorkspaceReady" && e.ActorId is not null && e.StreamId.StartsWith("thread-"))
                .Select(e => (Thread: long.Parse(e.StreamId[7..]), Agent: e.ActorId!.Value)).Distinct().ToList();
            if (touched.Count == 0) return;
            try
            {
                using var c = db.Open();
                foreach (var (thread, agent) in touched)
                {
                    views.Touched(thread, agent);
                    foreach (var (id, channel) in c.Query<(long, long)>("SELECT id, channel_id FROM canvases WHERE thread_id=@thread AND opened_by=@agent AND status='open' AND kind IN @kinds",
                        new { thread, agent, kinds = WorkspaceKinds }))
                        _ = rt.ToChannel(channel, "canvas-live", new { id, threadId = thread, channelId = channel });
                }
            }
            catch (Exception e) { log.LogWarning(e, "couldn't tell browsers that a workspace changed"); }
        });
    }

    /// <summary>The kinds whose canvases show an agent's workspace live.</summary>
    public static readonly string[] WorkspaceKinds = [ChangesCanvas.Id, PreviewCanvas.Id];
}
