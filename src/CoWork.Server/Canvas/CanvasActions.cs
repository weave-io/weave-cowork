using System.Text.Json.Nodes;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>One action as Actions to run has it (<c>canvas_actions</c>): what was asked of which canvas, by whom, and how far it got.</summary>
public sealed class CanvasActionRow
{
    public long Id { get; set; } public long CanvasId { get; set; } public long ThreadId { get; set; } public long ChannelId { get; set; }
    public string Kind { get; set; } = ""; public string Action { get; set; } = ""; public string? Input { get; set; }
    public int Asks { get; set; } public string State { get; set; } = "";
    public long? AskPostId { get; set; } public string? Answer { get; set; } public long? AnsweredBy { get; set; }
    public long RequestedBy { get; set; } public long? Behalf { get; set; } public string? Correlation { get; set; }
    public long RequestedAt { get; set; } public long? StartedAt { get; set; } public long? FinishedAt { get; set; }
    public string? Because { get; set; } public string? Outcome { get; set; }

    /// <summary>It acted or it failed: nothing more happens to it.</summary>
    public bool Finished => State is CanvasActions.Acted or CanvasActions.Failed;
    /// <summary>Nobody has to allow it, or whoever answers for the agent did; it may start.</summary>
    public bool Allowed => Asks == 0 || Answer == "allow";
    public JsonNode? InputNode => Input is null ? null : JsonNode.Parse(Input);
}

/// <summary>What Request action recorded: the action's id, its canvas, and whether it waits for an ask first.</summary>
public sealed record CanvasActionRequest(long ActionId, long CanvasId, string Title, string Action, bool Asks);

/// <summary>
/// The commands on a canvas's actions (docs/architecture/event-model/canvas-service-action.html). An action is a fact first, with its facts in
/// its own stream, <c>canvas-action-{id}</c> (so a canvas's version stays the version of its state):
/// <list type="bullet">
/// <item>Request action: the canvas is open (and its thread isn't archived), its kind declares the action and the input matches the action's schema. Records
/// CanvasActionRequested and nothing more; one an agent asks for, declared with <c>asks</c>, waits for whoever answers for the agent.</item>
/// <item>Raise ask (from Run action): the Ask contract into Conversation's asks, PermissionRequested on the thread's stream, answered by
/// PermissionGranted or PermissionDenied.</item>
/// <item>Start action (from Run action): an allowed action goes to its kind once, CanvasActionStarted; who sends it then is the automation.</item>
/// <item>Record action outcome: what the kind (or, for a service kind, its canvas service) answered, CanvasActed or CanvasActionFailed; and a
/// denied, closed or lost one fails here too. An action records one outcome: a second is ignored.</item>
/// </list>
/// </summary>
public sealed class CanvasActions(Db db, IEventStore store, CanvasRegistry registry)
{
    public const string AskAbout = "canvas-action";
    public const string Requested = "requested", Asking = "asking", Started = "started", Acted = "acted", Failed = "failed";
    public const int MostOutcome = 2000;

    public static string Stream(long actionId) => $"canvas-action-{actionId}";

    /// <summary>What a kind answered besides its recorded text (a page's reading, a screenshot), for the agent waiting on it: kept in memory for
    /// a few minutes, never recorded.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<long, (string? Detail, string? Png, DateTime At)> _kept = new();
    public static TimeSpan KeptFor = TimeSpan.FromMinutes(5);

    public void Keep(long actionId, string? detail, string? png)
    {
        foreach (var old in _kept.Where(k => DateTime.UtcNow - k.Value.At > KeptFor).Select(k => k.Key).ToList()) _kept.TryRemove(old, out _);
        if (detail is not null || png is not null) _kept[actionId] = (detail, png, DateTime.UtcNow);
    }

    public (string? Detail, string? Png) Take(long actionId) => _kept.TryRemove(actionId, out var k) ? (k.Detail, k.Png) : (null, null);
    public static string RequestIdOf(long actionId) => $"canvas-action-{actionId}";
    public static long? IdOf(string? requestId) =>
        requestId is not null && requestId.StartsWith("canvas-action-", StringComparison.Ordinal) && long.TryParse(requestId["canvas-action-".Length..], out var id) ? id : null;

    public CanvasActionRequest Request(long canvasId, CanvasActor by, string action, JsonNode? input)
    {
        CanvasActionRequest? result = null;
        var given = input?.DeepClone() ?? new JsonObject();
        store.Append(ctx =>
        {
            var row = ctx.Query<CanvasRow>("SELECT * FROM canvases WHERE id=@canvasId", new { canvasId }).FirstOrDefault()
                ?? throw new CanvasRefusedException(404, $"There's no canvas {canvasId}.");
            if (row.Status != "open") throw new CanvasRefusedException(400, $"\"{row.Title}\" is closed, so nothing runs on it.", row.Version);
            if (Canvases.ArchivedRefusal(ctx, row) is { } archived) throw new CanvasRefusedException(409, archived, row.Version);
            var k = registry.Find(row.Kind) ?? throw new CanvasRefusedException(400, $"\"{row.Title}\" is a {row.Kind}, a kind this server no longer has.", row.Version);
            var label = k.Declaration.ALabel;
            if (k.Declaration.Package is { Removed: true })
                throw new CanvasRefusedException(400, $"{k.Declaration.Label} was removed from this server, so \"{row.Title}\" is read-only now.", row.Version);
            if (k.Declaration.Actions.Count == 0)
                throw new CanvasRefusedException(400, $"{char.ToUpperInvariant(label[0])}{label[1..]} has no actions{(k.Declaration.StateSchema is null ? "" : ": change its state with cowork_canvas_write instead")}.", row.Version);
            var declared = k.Declaration.Actions.FirstOrDefault(a => a.Name == action)
                ?? throw new CanvasRefusedException(400, $"{char.ToUpperInvariant(label[0])}{label[1..]} has no action called \"{action}\". Its actions: {string.Join(", ", k.Declaration.Actions.Select(a => a.Name))}.", row.Version);
            if (CanvasSchema.Check(declared.InputSchema, given) is { } why) throw new CanvasRefusedException(400, $"That isn't what {action} takes: {why}.", row.Version);
            // asks are for agents: a person who asks for an action does it themselves
            var byAgent = ctx.Scalar<string?>("SELECT kind FROM members WHERE id=@m", new { m = by.MemberId }) == "agent";
            var id = ctx.NextId("canvas_actions");
            result = new(id, canvasId, row.Title, action, declared.Asks && byAgent);
            return [new NewEvent(Stream(id), "CanvasActionRequested", new
            {
                actionId = id, canvasId, threadId = row.ThreadId, channelId = row.ChannelId, kind = row.Kind, action, input = given, asks = result.Asks,
            }, by.MemberId, by.OnBehalfOf, by.Correlation, ExpectedVersion: 0)];
        });
        return result!;
    }

    /// <summary>Raise ask: whoever answers for the agent gets Allow and Deny; everyone else sees whom it waits for.</summary>
    public void RaiseAsk(long actionId) => store.Append(ctx =>
    {
        var a = Row(ctx, actionId);
        if (a is null || a.State != Requested || a.Asks == 0) return [];
        var canvas = ctx.Query<CanvasRow>("SELECT * FROM canvases WHERE id=@id", new { id = a.CanvasId }).First();
        var kind = registry.Find(a.Kind)?.Declaration;
        var declared = kind?.Actions.FirstOrDefault(x => x.Name == a.Action);
        var handle = ctx.Scalar<string>("SELECT handle FROM members WHERE id=@m", new { m = a.RequestedBy }) ?? "the agent";
        var input = a.InputNode is JsonObject { Count: > 0 } o ? o.ToJsonString() : null;
        var ask = Asks.Ask(ctx, new Ask(a.ThreadId, a.RequestedBy, RequestIdOf(actionId), $"{handle} wants to {a.Action} “{canvas.Title}”",
            declared?.Description ?? a.Action,
            [new("allow", "Allow", "allow_once"), new("deny", "Deny", "reject_once")], About: AskAbout,
            Details: new Dictionary<string, object?>
            {
                ["actionId"] = actionId, ["canvasId"] = a.CanvasId, ["canvas"] = canvas.Title, ["kind"] = a.Kind, ["kindLabel"] = kind?.Label ?? a.Kind,
                ["action"] = a.Action, ["input"] = input,
            }), a.Behalf, a.Correlation);
        return [ask with { Causation = Position(ctx, actionId, "CanvasActionRequested") }];
    });

    /// <summary>Start action: an allowed action goes to its kind, once. Returns it when this call started it, null when it isn't allowed yet or
    /// something else already started or finished it.</summary>
    public CanvasActionRow? Start(long actionId)
    {
        CanvasActionRow? started = null;
        store.Append(ctx =>
        {
            started = null;
            var a = Row(ctx, actionId);
            if (a is null || a.State is not (Requested or Asking) || !a.Allowed) return [];
            started = a;
            var cause = a.AskPostId is { } post
                ? ctx.Scalar<long?>("SELECT position FROM events WHERE stream_id=@s AND type='PermissionGranted' AND json_extract(data,'$.postId')=@post", new { s = $"thread-{a.ThreadId}", post })
                : Position(ctx, actionId, "CanvasActionRequested");
            return [new NewEvent(Stream(actionId), "CanvasActionStarted", Facts(a), null, a.Behalf, a.Correlation, Causation: cause)];
        });
        return started;
    }

    /// <summary>Record action outcome: CanvasActed, or CanvasActionFailed with why (<c>failed</c>: the kind said so; <c>denied</c>,
    /// <c>closed</c>, <c>gone</c>). False when the action had an outcome already.</summary>
    public bool Record(long actionId, bool ok, string text, string? because = null)
    {
        var recorded = false;
        var said = Short(text);
        store.Append(ctx =>
        {
            recorded = false;
            var a = Row(ctx, actionId);
            if (a is null || a.Finished) return [];
            recorded = true;
            return [ok
                ? new NewEvent(Stream(actionId), "CanvasActed", new { actionId, canvasId = a.CanvasId, threadId = a.ThreadId, channelId = a.ChannelId, kind = a.Kind, action = a.Action, text = said },
                    null, a.Behalf, a.Correlation)
                : new NewEvent(Stream(actionId), "CanvasActionFailed", new { actionId, canvasId = a.CanvasId, threadId = a.ThreadId, channelId = a.ChannelId, kind = a.Kind, action = a.Action,
                    because = because ?? "failed", text = said }, null, a.Behalf, a.Correlation)];
        });
        return recorded;
    }

    /// <summary>Waits until the action has an outcome, or <paramref name="limit"/> runs out; returns it as it is then. It wakes on the action's
    /// own events, and looks again every second besides.</summary>
    public async Task<CanvasActionRow> Outcome(long actionId, TimeSpan limit, CancellationToken ct = default)
    {
        using var signal = new SemaphoreSlim(0);
        var stream = Stream(actionId);
        using var _ = store.Subscribe(batch => { if (batch.Any(e => e.StreamId == stream)) try { signal.Release(); } catch (Exception) { } });
        var end = DateTime.UtcNow + limit;
        while (true)
        {
            CanvasActionRow row;
            using (var c = db.Open()) row = Find(c, actionId)!;
            var left = end - DateTime.UtcNow;
            if (row.Finished || left <= TimeSpan.Zero) return row;
            await signal.WaitAsync(left < TimeSpan.FromSeconds(1) ? left : TimeSpan.FromSeconds(1), ct);
        }
    }

    static object Facts(CanvasActionRow a) => new { actionId = a.Id, canvasId = a.CanvasId, threadId = a.ThreadId, channelId = a.ChannelId, kind = a.Kind, action = a.Action };

    static string Short(string s) => s.Length > MostOutcome ? s[..MostOutcome] + "…" : s;

    static long? Position(IDecisionContext ctx, long actionId, string type) =>
        ctx.Scalar<long?>("SELECT position FROM events WHERE stream_id=@s AND type=@type ORDER BY version LIMIT 1", new { s = Stream(actionId), type });

    static CanvasActionRow? Row(IDecisionContext ctx, long id) => ctx.Query<CanvasActionRow>("SELECT * FROM canvas_actions WHERE id=@id", new { id }).FirstOrDefault();

    // ---- reading Actions to run ----

    public static CanvasActionRow? Find(SqliteConnection c, long id) => c.QueryFirstOrDefault<CanvasActionRow>("SELECT * FROM canvas_actions WHERE id=@id", new { id });

    /// <summary>The actions not finished yet, oldest first: Run action's to-do list.</summary>
    public static IReadOnlyList<CanvasActionRow> ToRun(SqliteConnection c) =>
        c.Query<CanvasActionRow>("SELECT * FROM canvas_actions WHERE state IN ('requested','asking') ORDER BY id").ToList();

    /// <summary>The latest actions on a canvas, newest first.</summary>
    public static IReadOnlyList<CanvasActionRow> On(SqliteConnection c, long canvasId, int limit = 5) =>
        c.Query<CanvasActionRow>("SELECT * FROM canvas_actions WHERE canvas_id=@canvasId ORDER BY id DESC LIMIT @limit", new { canvasId, limit }).ToList();
}
