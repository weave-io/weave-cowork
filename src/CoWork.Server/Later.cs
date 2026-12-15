using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>Later (Conversation; everyday conversation, slice 5): one person's saved messages and reminders, read from their own streams' tables.
/// A reminder is due once its time has passed: read from the clock here, never recorded.</summary>
public static class Later
{
    /// <summary>How far ahead a reminder may be set.</summary>
    public static readonly long MostAheadMs = 366L * 24 * 3600 * 1000;

    public static string? DueProblem(long? dueAt) =>
        dueAt is not { } at ? "Say when." : at > Db.Now() + MostAheadMs ? "That's too far ahead (a year at most)." : null;

    public sealed class ReminderRow
    {
        public string Id { get; set; } = ""; public long PostId { get; set; } public long DueAt { get; set; } public long SetBy { get; set; }
        public string? Note { get; set; } public long CreatedAt { get; set; }
    }

    /// <summary>This person's open reminders on posts they still see, soonest first.</summary>
    public static List<ReminderRow> Reminders(SqliteConnection c, long me) =>
        c.Query<ReminderRow>("SELECT id, post_id, due_at, set_by, note, created_at FROM reminders WHERE person_id=@me AND state='open' ORDER BY due_at", new { me })
            .Where(r => Q.Post(c, r.PostId) is { } p && Access.CanSee(c, p.ChannelId, me)).ToList();

    public static object For(SqliteConnection c, long me, long now)
    {
        var saved = c.Query<PostRow>(Q.PostSelect + " JOIN saved_posts s ON s.post_id = p.id AND s.person_id=@me ORDER BY s.saved_at DESC", new { me })
            .Where(p => Access.CanSee(c, p.ChannelId, me)).ToList();
        return new
        {
            saved = saved.Select(p => new { post = Q.PostDto(p), channelName = Q.Channel(c, p.ChannelId)?.Name }),
            reminders = Reminders(c, me).Select(r => Shown(c, r, now)),
            scheduled = SendWhatsDue.For(c, me),
        };
    }

    public static object Shown(SqliteConnection c, ReminderRow r, long now)
    {
        var p = Q.Post(c, r.PostId)!;
        return new
        {
            id = r.Id, postId = r.PostId, channelId = p.ChannelId, channelName = Q.Channel(c, p.ChannelId)?.Name, threadId = p.ThreadId, authorId = p.AuthorId,
            excerpt = p.Body.Length > 160 ? p.Body[..160] + "…" : p.Body, dueAt = r.DueAt, due = r.DueAt <= now, setBy = r.SetBy, note = r.Note,
            threadRoot = p.ThreadId ?? p.Id,     // the thread it's about: an agent's reminder shows there too, for the person it's for
        };
    }
}
