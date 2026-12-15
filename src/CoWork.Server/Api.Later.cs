using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

/// <summary>A reminder: when it's due (milliseconds since 1970), and an optional note of what to do.</summary>
public record ReminderBody(long? DueAt, string? Note);

public static partial class Api
{
    /// <summary>
    /// Later and pins (Conversation; everyday conversation, slice 5). A person saves a message, or asks to be reminded about it, for themselves
    /// only (their person-{id} stream); anyone who sees a message may pin it to its channel (the channel's stream), and everyone sees the pin.
    /// </summary>
    static void MapLater(RouteGroupBuilder authed)
    {
        authed.MapPut("/posts/{id:long}/saved", (long id, HttpContext ctx, Db db, IEventStore store) => Save(id, true, Me(ctx), db, store));
        authed.MapDelete("/posts/{id:long}/saved", (long id, HttpContext ctx, Db db, IEventStore store) => Save(id, false, Me(ctx), db, store));

        authed.MapPost("/posts/{id:long}/reminders", (long id, ReminderBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            if (Seen(db, id, me) is not { } post) return Err(404, "No such message.");
            if (Later.DueProblem(b.DueAt) is { } problem) return Err(400, problem);
            var reminderId = "rem-" + Guid.NewGuid().ToString("N")[..12];
            var note = string.IsNullOrWhiteSpace(b.Note) ? null : b.Note.Trim()[..Math.Min(b.Note.Trim().Length, 280)];
            store.Append([new NewEvent($"person-{me}", "ReminderSet", new { reminderId, personId = me, postId = post.Id, dueAt = b.DueAt!.Value, note }, me)]);
            return Results.Ok(new { id = reminderId, dueAt = b.DueAt });
        });
        authed.MapPut("/reminders/{id}", (string id, ReminderBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            if (Later.DueProblem(b.DueAt) is { } problem) return Err(400, problem);
            return ChangeReminder(id, Me(ctx), db, store, "ReminderMoved", new { reminderId = id, dueAt = b.DueAt!.Value });
        });
        authed.MapPost("/reminders/{id}/done", (string id, HttpContext ctx, Db db, IEventStore store) => ChangeReminder(id, Me(ctx), db, store, "ReminderDone", new { reminderId = id }));
        authed.MapDelete("/reminders/{id}", (string id, HttpContext ctx, Db db, IEventStore store) => ChangeReminder(id, Me(ctx), db, store, "ReminderCancelled", new { reminderId = id }));

        authed.MapGet("/later", (HttpContext ctx, Db db) =>
        {
            var me = Me(ctx);
            using var c = db.Open();
            return Results.Ok(Later.For(c, me, Db.Now()));
        });

        authed.MapPut("/posts/{id:long}/pin", (long id, HttpContext ctx, Db db, IEventStore store) => Pin(id, true, Me(ctx), db, store));
        authed.MapDelete("/posts/{id:long}/pin", (long id, HttpContext ctx, Db db, IEventStore store) => Pin(id, false, Me(ctx), db, store));
        authed.MapGet("/channels/{id:long}/pins", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!Access.CanSee(c, id, Me(ctx))) return Err(404, "No such channel.");
            var rows = c.Query<PostRow>(Q.PostSelect + " JOIN pins pn ON pn.post_id = p.id WHERE pn.channel_id=@id ORDER BY pn.pinned_at DESC", new { id }).ToList();
            return Results.Ok(rows.Select(p => Q.PostDto(p)));
        });
    }

    /// <summary>The post, if this person can see it and it's something a person can save, be reminded of or pin.</summary>
    static PostRow? Seen(Db db, long id, long me)
    {
        using var c = db.Open();
        return Q.Post(c, id) is { } p && Access.CanSee(c, p.ChannelId, me) && Reactions.Reactable.Contains(p.Kind) ? p : null;
    }

    static IResult Save(long id, bool save, long me, Db db, IEventStore store)
    {
        if (Seen(db, id, me) is null) return Err(404, "No such message.");
        store.Append(ctx =>
        {
            var saved = ctx.Scalar<int>("SELECT COUNT(*) FROM saved_posts WHERE person_id=@me AND post_id=@id", new { me, id }) > 0;
            return save == saved ? [] : [new NewEvent($"person-{me}", save ? "MessageSaved" : "MessageUnsaved", new { postId = id }, me)];
        });
        return Results.Ok(new { saved = save });
    }

    static IResult ChangeReminder(string id, long me, Db db, IEventStore store, string type, object data)
    {
        using (var c = db.Open())
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM reminders WHERE id=@id AND person_id=@me AND state='open'", new { id, me }) == 0) return Err(404, "No such reminder.");
        store.Append([new NewEvent($"person-{me}", type, data, me)]);
        return Results.Ok(new { ok = true });
    }

    static IResult Pin(long id, bool pin, long me, Db db, IEventStore store)
    {
        if (Seen(db, id, me) is not { } post) return Err(404, "No such message.");
        store.Append(ctx =>
        {
            var pinned = ctx.Scalar<int>("SELECT COUNT(*) FROM pins WHERE post_id=@id", new { id }) > 0;
            return pin == pinned ? [] : [new NewEvent($"channel-{post.ChannelId}", pin ? "MessagePinned" : "MessageUnpinned", new { postId = id, channelId = post.ChannelId, threadId = post.ThreadId }, me)];
        });
        return Results.Ok(new { pinned = pin });
    }
}
