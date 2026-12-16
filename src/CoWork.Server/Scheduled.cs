using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Scheduled messages (Conversation; everyday conversation, slice 8). Its author schedules a message (MessageScheduled, in person-{id}); the
/// automation "Send what's due" works through the ones whose time has come and sends each with the ordinary Post command, as its author and
/// with its own client id, so a send that is tried again is the same post. A mention in it gives the work then. If the author can no longer
/// see the channel, it isn't sent, and the author is told in Activity (ScheduledMessageNotSent).
/// </summary>
public sealed class SendWhatsDue(Db db, IEventStore store, Dispatcher dispatcher, ILogger<SendWhatsDue> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(2);
    readonly SemaphoreSlim _wake = new(0);

    sealed class Row { public string Id { get; set; } = ""; public long AuthorId { get; set; } public long ChannelId { get; set; } public long? ThreadId { get; set; } public string Body { get; set; } = ""; public string ClientId { get; set; } = ""; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => e.Type is "MessageScheduled" or "ScheduledMessageChanged")) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try { await SendDue(); }
            catch (Exception e) { log.LogWarning(e, "scheduled messages couldn't be sent"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Sends every scheduled message whose time has come.</summary>
    public async Task SendDue()
    {
        List<Row> due;
        using (var c = db.Open())
            due = c.Query<Row>("SELECT id, author_id, channel_id, thread_id, body, client_id FROM scheduled_messages WHERE state='waiting' AND send_at<=@now ORDER BY send_at", new { now = Db.Now() }).ToList();
        foreach (var s in due) await Send(s);
    }

    async Task Send(Row s)
    {
        string? why;
        using (var c = db.Open())
            why = Q.Channel(c, s.ChannelId) is null ? "the channel was deleted"
                : !Access.CanSee(c, s.ChannelId, s.AuthorId) ? "you can't see the channel any more"
                : Q.Channel(c, s.ChannelId)!.Kind == "voice" ? "voice channels have no posts"
                : s.ThreadId is { } t && Q.Post(c, t) is null ? "its thread was deleted"
                : s.ThreadId is { } a && ThreadCommands.IsArchived(new ReadContext(c), a) ? "its thread was archived"
                : null;
        if (why is not null)
        {
            store.Append(d => d.Scalar<string?>("SELECT state FROM scheduled_messages WHERE id=@id", new { id = s.Id }) != "waiting" ? []
                : [new NewEvent($"person-{s.AuthorId}", "ScheduledMessageNotSent", new { scheduledId = s.Id, channelId = s.ChannelId, why }, s.AuthorId)]);
            return;
        }
        var postId = await dispatcher.Post(s.AuthorId, s.ChannelId, s.ThreadId, s.Body, null, s.ClientId);
        if (postId is null) return;
        store.Append(d => d.Scalar<string?>("SELECT state FROM scheduled_messages WHERE id=@id", new { id = s.Id }) != "waiting" ? []
            : [new NewEvent($"person-{s.AuthorId}", "ScheduledMessageSent", new { scheduledId = s.Id, channelId = s.ChannelId, postId }, s.AuthorId)]);
    }

    /// <summary>This person's scheduled messages that are waiting, or that couldn't be sent and they haven't dismissed, soonest first.</summary>
    public static List<Shown> For(SqliteConnection c, long me) =>
        c.Query<(string Id, long ChannelId, long? ThreadId, string Body, long SendAt, string State, string? Why)>(
            "SELECT id, channel_id, thread_id, body, send_at, state, why FROM scheduled_messages WHERE author_id=@me AND state IN ('waiting','not-sent') ORDER BY send_at", new { me })
            .Select(s => new Shown(s.Id, s.ChannelId, Q.Channel(c, s.ChannelId)?.Name, s.ThreadId, s.Body, s.SendAt, s.State, s.Why))
            .ToList();

    /// <summary>A scheduled message as its author sees it.</summary>
    public sealed record Shown(
        [property: System.Text.Json.Serialization.JsonPropertyName("id")] string Id, [property: System.Text.Json.Serialization.JsonPropertyName("channelId")] long ChannelId,
        [property: System.Text.Json.Serialization.JsonPropertyName("channelName")] string? ChannelName, [property: System.Text.Json.Serialization.JsonPropertyName("threadId")] long? ThreadId,
        [property: System.Text.Json.Serialization.JsonPropertyName("body")] string Body, [property: System.Text.Json.Serialization.JsonPropertyName("sendAt")] long SendAt,
        [property: System.Text.Json.Serialization.JsonPropertyName("state")] string State, [property: System.Text.Json.Serialization.JsonPropertyName("why")] string? Why);
}
