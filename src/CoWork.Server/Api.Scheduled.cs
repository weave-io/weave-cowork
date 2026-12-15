using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

/// <summary>A message to send later: what it says, when, and (for a reply) its thread.</summary>
public record ScheduleBody(string? Body, long? SendAt, long? ThreadId);

public static partial class Api
{
    /// <summary>Scheduled messages (slice 8): only their author sees or changes them, in their own stream.</summary>
    static void MapScheduled(RouteGroupBuilder authed)
    {
        authed.MapPost("/channels/{id:long}/scheduled", (long id, ScheduleBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            var body = (b.Body ?? "").Trim();
            using (var c = db.Open())
            {
                if (Q.Channel(c, id) is not { } ch || !Access.CanSee(c, id, me)) return Err(404, "No such channel.");
                if (ch.Kind == "voice") return Err(400, "Voice channels have no posts.");
                if (b.ThreadId is { } t && (Q.Post(c, t) is not { } root || root.ChannelId != id || root.ThreadId is not null)) return Err(400, "That thread doesn't exist.");
            }
            if (body.Length == 0) return Err(400, "Write something first.");
            if (body.Length > 8000) return Err(400, "That's too long (8,000 characters at most).");
            if (b.SendAt is not { } at || at <= Db.Now()) return Err(400, "Pick a time that hasn't passed.");
            if (at > Db.Now() + Later.MostAheadMs) return Err(400, "That's too far ahead (a year at most).");
            var scheduledId = "sch-" + Guid.NewGuid().ToString("N")[..12];
            store.Append([new NewEvent($"person-{me}", "MessageScheduled", new { scheduledId, channelId = id, threadId = b.ThreadId, body, sendAt = at, clientId = scheduledId }, me)]);
            return Results.Ok(new { id = scheduledId, sendAt = at });
        });
        authed.MapGet("/scheduled", (HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            return Results.Ok(Scheduled(c, Me(ctx)));
        });
        authed.MapPut("/scheduled/{id}", (string id, ScheduleBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            if (!Waiting(db, id, me)) return Err(404, "No such scheduled message.");
            if (b.SendAt is { } at && (at <= Db.Now() || at > Db.Now() + Later.MostAheadMs)) return Err(400, "Pick a time that hasn't passed, within a year.");
            var body = b.Body?.Trim();
            if (body is { Length: 0 }) return Err(400, "Write something first.");
            store.Append([new NewEvent($"person-{me}", "ScheduledMessageChanged", new { scheduledId = id, body, sendAt = b.SendAt }, me)]);
            return Results.Ok(new { ok = true });
        });
        authed.MapDelete("/scheduled/{id}", (string id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
                if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM scheduled_messages WHERE id=@id AND author_id=@me AND state IN ('waiting','not-sent')", new { id, me }) == 0) return Err(404, "No such scheduled message.");
            store.Append([new NewEvent($"person-{me}", "ScheduledMessageCancelled", new { scheduledId = id }, me)]);
            return Results.Ok(new { ok = true });
        });
        // send it now: the same message, at once (Send what's due sends it as soon as its time is now)
        authed.MapPost("/scheduled/{id}/send", async (string id, HttpContext ctx, Db db, IEventStore store, SendWhatsDue sender) =>
        {
            var me = Me(ctx);
            if (!Waiting(db, id, me)) return Err(404, "No such scheduled message.");
            store.Append([new NewEvent($"person-{me}", "ScheduledMessageChanged", new { scheduledId = id, sendAt = Db.Now() }, me)]);
            await sender.SendDue();
            return Results.Ok(new { ok = true });
        });
    }

    static List<SendWhatsDue.Shown> Scheduled(Microsoft.Data.Sqlite.SqliteConnection c, long me) => SendWhatsDue.For(c, me);

    static bool Waiting(Db db, string id, long me)
    {
        using var c = db.Open();
        return c.ExecuteScalar<int>("SELECT COUNT(*) FROM scheduled_messages WHERE id=@id AND author_id=@me AND state='waiting'", new { id, me }) > 0;
    }
}
