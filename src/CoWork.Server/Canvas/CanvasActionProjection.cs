using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// Actions to run, inline (<c>canvas_actions</c>): from each action's own stream (CanvasActionRequested, CanvasActionStarted, CanvasActed,
/// CanvasActionFailed) and from the ask Run action raised for it and its answer (PermissionRequested about <c>canvas-action</c>,
/// PermissionGranted, PermissionDenied). The ask's card in the thread shows what the action came to.
/// </summary>
public sealed class CanvasActionProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CanvasActionRequested":
                x.Execute(@"INSERT INTO canvas_actions(id, canvas_id, thread_id, channel_id, kind, action, input, asks, state, requested_by, behalf, correlation, requested_at)
                    VALUES (@id,@canvas,@t,@ch,@kind,@action,@input,@asks,'requested',@by,@behalf,@corr,@at)",
                    new { id = e.Long("actionId"), canvas = e.Long("canvasId"), t = e.Long("threadId"), ch = e.Long("channelId"), kind = e.Str("kind"), action = e.Str("action"),
                          input = e.Data.TryGetProperty("input", out var input) && input.ValueKind != JsonValueKind.Null ? input.GetRawText() : null,
                          asks = e.Bool("asks") ? 1 : 0, by = e.ActorId ?? 0, behalf = e.OnBehalfOf, corr = e.Correlation, at = e.OccurredAt });
                break;
            case "PermissionRequested" when e.Str("about") == CanvasActions.AskAbout && CanvasActions.IdOf(e.Str("requestId")) is { } asked:
                x.Execute("UPDATE canvas_actions SET state='asking', ask_post_id=@post WHERE id=@asked AND state='requested'", new { post = e.Long("postId"), asked });
                break;
            case "PermissionGranted":
            case "PermissionDenied":
                x.Execute("UPDATE canvas_actions SET answer=@answer, answered_by=@by WHERE ask_post_id=@post AND state='asking'",
                    new { answer = e.Type == "PermissionDenied" ? "deny" : "allow", by = e.ActorId, post = e.Long("postId") });
                break;
            case "CanvasActionStarted":
                x.Execute("UPDATE canvas_actions SET state='started', started_at=@at WHERE id=@id", new { id = e.Long("actionId"), at = e.OccurredAt });
                break;
            case "CanvasActed":
            case "CanvasActionFailed":
            {
                var id = e.Long("actionId");
                var acted = e.Type == "CanvasActed";
                x.Execute("UPDATE canvas_actions SET state=@state, because=@because, outcome=@text, finished_at=@at WHERE id=@id",
                    new { id, state = acted ? CanvasActions.Acted : CanvasActions.Failed, because = e.Str("because"), text = e.Str("text"), at = e.OccurredAt });
                // its ask's card says what came of it
                if (x.Scalar<long?>("SELECT ask_post_id FROM canvas_actions WHERE id=@id", new { id }) is { } post)
                    ThreadProjection.Meta(x, post, e.Position, m => { m["outcome"] = acted ? "acted" : e.Str("because"); m["outcomeText"] = e.Str("text"); m["outcomeAt"] = e.OccurredAt; });
                break;
            }
            case "ChannelDeleted":
                x.Execute("DELETE FROM canvas_actions WHERE channel_id=@ch", new { ch = e.Long("channelId") });
                break;
        }
    }

    /// <summary>The ask's card of an action, for the live line.</summary>
    public static long? AskPostOf(Microsoft.Data.Sqlite.SqliteConnection c, long actionId) =>
        Dapper.SqlMapper.ExecuteScalar<long?>(c, "SELECT ask_post_id FROM canvas_actions WHERE id=@actionId", new { actionId });
}

/// <summary>
/// Run action, an automation (docs/architecture/event-model/canvas-service-action.html): it works through Actions to run and sends commands.
/// An action declared with asks gets Raise ask; a denied one, or one whose canvas closed first, fails (Record action outcome); an allowed one
/// gets Start action, and then goes to its kind: a built-in kind acts in-process, and what it answers is recorded; a service kind's goes to its
/// canvas service (<see cref="CanvasServices.Act"/>), whose Outcome is recorded when it comes, and waits while the service isn't connected. It
/// wakes when the events its
/// view follows are committed, and every few seconds besides, so a restart or a missed wake loses nothing. An action a built-in kind was running
/// when the server stopped can't be finished: it fails as gone.
/// </summary>
public sealed class RunAction(Db db, CanvasActions actions, CanvasRegistry registry, CanvasServices services, IEventStore store, ILogger<RunAction> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(5);
    static readonly HashSet<string> Wakers = ["CanvasActionRequested", "PermissionGranted", "PermissionDenied", "CanvasClosed", "CanvasServiceConnected"];
    readonly SemaphoreSlim _wake = new(0);
    readonly SemaphoreSlim _once = new(1, 1);
    readonly System.Collections.Concurrent.ConcurrentDictionary<long, Task> _running = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => Wakers.Contains(e.Type))) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        try { FailWhatWasRunning(); } catch (Exception e) { log.LogWarning(e, "couldn't end the actions that were running when the server stopped"); }
        while (!ct.IsCancellationRequested)
        {
            try { await Once(ct); }
            catch (Exception e) { log.LogWarning(e, "run action couldn't run"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
        await Task.WhenAll(_running.Values);
    }

    /// <summary>Goes through Actions to run once.</summary>
    public async Task Once(CancellationToken ct = default)
    {
        await _once.WaitAsync(ct);
        try
        {
            List<(CanvasActionRow Action, CanvasRow? Canvas, string? Answerer)> todo;
            using (var c = db.Open())
                todo = Db.Snapshot(c, () => CanvasActions.ToRun(c).Select(a => (a, Canvases.Find(c, a.CanvasId),
                    a.AnsweredBy is { } by ? Dapper.SqlMapper.ExecuteScalar<string?>(c, "SELECT display_name FROM members WHERE id=@by", new { by }) : null)).ToList());
            foreach (var (a, canvas, answerer) in todo)
            {
                if (canvas is not { Status: "open" }) { actions.Record(a.Id, false, $"\"{canvas?.Title ?? "The canvas"}\" was closed before {a.Action} ran.", "closed"); continue; }
                if (a.Asks == 1 && a.State == CanvasActions.Requested) { actions.RaiseAsk(a.Id); continue; }
                if (a.Answer == "deny") { actions.Record(a.Id, false, $"{answerer ?? "Whoever answers for the agent"} denied it.", "denied"); continue; }
                if (!a.Allowed) continue;
                if (registry.Find(a.Kind) is not { } kind) { actions.Record(a.Id, false, $"This server no longer has the {a.Kind} kind.", "gone"); continue; }
                if (kind is ServiceCanvas waits && !services.IsOnline(waits.PackageId)) continue;        // it waits for its service
                if (actions.Start(a.Id) is not { } started) continue;
                _running[a.Id] = kind is ServiceCanvas service ? Send(service, started) : Act(kind, started, ct);
            }
        }
        finally { _once.Release(); }
    }

    async Task Act(ICanvasKind kind, CanvasActionRow a, CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            var outcome = await kind.Act(new CanvasAct(a.CanvasId, a.Action, a.InputNode, a.RequestedBy, a.Behalf, a.Id), ct);
            actions.Keep(a.Id, outcome.Detail, outcome.Png);
            actions.Record(a.Id, outcome.Ok, outcome.Text);
        }
        catch (Exception e)
        {
            log.LogWarning(e, "canvas action {Action} failed", a.Id);
            actions.Record(a.Id, false, $"{a.Action} failed: {e.Message}");
        }
        finally { _running.TryRemove(a.Id, out _); }
    }

    async Task Send(ServiceCanvas kind, CanvasActionRow a)
    {
        await Task.Yield();
        try
        {
            if (!await services.Act(kind, a))
                actions.Record(a.Id, false, $"{kind.Declaration.Service} went away before it got {a.Action}: ask for it again once it's back.", "gone");
        }
        finally { _running.TryRemove(a.Id, out _); }
    }

    /// <summary>The actions a built-in kind was running when the server stopped: nothing will answer for them now.</summary>
    void FailWhatWasRunning()
    {
        List<CanvasActionRow> started;
        using (var c = db.Open()) started = Dapper.SqlMapper.Query<CanvasActionRow>(c, "SELECT * FROM canvas_actions WHERE state='started'").ToList();
        foreach (var a in started.Where(a => !_running.ContainsKey(a.Id)))
            actions.Record(a.Id, false, $"The server stopped while {a.Action} ran: read the canvas to see whether it happened.", "gone");
    }
}
