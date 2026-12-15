namespace CoWork.Server;

/// <summary>
/// Later and pins (Conversation; everyday conversation, slice 5), inline. Saved messages and reminders come from a person's own stream
/// (person-{id}): MessageSaved, MessageUnsaved, ReminderSet, ReminderMoved, ReminderDone, ReminderCancelled. Pins come from the channel's
/// stream: MessagePinned, MessageUnpinned. Whether a reminder is due is read from the clock, never recorded (notifications are views).
/// </summary>
public sealed class LaterProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "MessageSaved":
                x.Execute("INSERT OR IGNORE INTO saved_posts(person_id, post_id, saved_at) VALUES (@p,@post,@at)", new { p = e.ActorId, post = e.Long("postId"), at = e.OccurredAt });
                break;
            case "MessageUnsaved":
                x.Execute("DELETE FROM saved_posts WHERE person_id=@p AND post_id=@post", new { p = e.ActorId, post = e.Long("postId") });
                break;
            case "ReminderSet":
                x.Execute(@"INSERT OR REPLACE INTO reminders(id, person_id, post_id, due_at, set_by, note, state, created_at)
                    VALUES (@id,@p,@post,@due,@by,@note,'open',@at)",
                    new { id = e.Str("reminderId"), p = e.Long("personId"), post = e.Long("postId"), due = e.Long("dueAt"), by = e.ActorId, note = e.Str("note"), at = e.OccurredAt });
                break;
            case "ReminderMoved":
                x.Execute("UPDATE reminders SET due_at=@due WHERE id=@id", new { id = e.Str("reminderId"), due = e.Long("dueAt") });
                break;
            case "ReminderDone":
                x.Execute("UPDATE reminders SET state='done' WHERE id=@id", new { id = e.Str("reminderId") });
                break;
            case "ReminderCancelled":
                x.Execute("UPDATE reminders SET state='cancelled' WHERE id=@id", new { id = e.Str("reminderId") });
                break;
            case "MessagePinned":
                x.Execute("INSERT OR REPLACE INTO pins(channel_id, post_id, pinned_by, pinned_at) VALUES (@ch,@post,@by,@at)",
                    new { ch = e.Long("channelId"), post = e.Long("postId"), by = e.ActorId, at = e.OccurredAt });
                x.Execute("UPDATE posts SET position=@pos WHERE id=@post", new { pos = e.Position, post = e.Long("postId") });
                break;
            case "MessageUnpinned":
                x.Execute("DELETE FROM pins WHERE post_id=@post", new { post = e.Long("postId") });
                x.Execute("UPDATE posts SET position=@pos WHERE id=@post", new { pos = e.Position, post = e.Long("postId") });
                break;
        }
    }
}
