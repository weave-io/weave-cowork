using Dapper;

namespace CoWork.Server;

public record ThreadTitleBody(string? Title);
public record OffTheRecordBody(bool Off);
public record ContinueBody(string? Body, string? ClientId);

/// <summary>Brief 8: threads you can find. The channel list's threads, a channel's "All threads", renaming a thread and reading it.</summary>
public static partial class Api
{
    static void MapThreads(RouteGroupBuilder authed)
    {
        // the channel list: per channel the caller sees, its most recently active threads that belong in the list, and how many it has
        authed.MapGet("/thread-list", async (HttpContext ctx, Db db, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            await runner.CatchUpAsync();          // unread counts include what the person just read or wrote
            using var c = db.Open();
            return Results.Ok(ThreadList.Sidebar(c, me, Db.Now()));
        });

        // "All threads": every thread in a channel that isn't archived, with a filter (open, waiting for me, done); ?archived=true: its archived threads
        authed.MapGet("/channels/{id:long}/threads", async (long id, string? filter, bool? archived, HttpContext ctx, Db db, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            await runner.CatchUpAsync();
            using var c = db.Open();
            if (!Access.CanSee(c, id, me)) return Err(404, "No such channel.");
            if (filter is not null && filter is not ("open" or "waiting" or "done" or "all")) return Err(400, "Filter by open, waiting or done.");
            return Results.Ok(ThreadList.InChannel(c, id, me, filter, archived == true));
        });

        // Archive thread (thread archive): whoever started it, whoever answers for one of its agents, or a project lead. It leaves the list for
        // Archived and takes no more posts; its history stays. 403 for anyone else, 409 while a turn runs or an ask waits, or once it's archived.
        authed.MapPost("/threads/{id:long}/archive", async (long id, HttpContext ctx, Db db, IEventStore store, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
            }
            ThreadCommands.ArchiveRefusal? refused = null;
            store.Append(dc =>
            {
                var batch = new Batch();
                refused = ThreadCommands.ArchiveThread(dc, batch, id, me, "person");
                return batch.Events;
            });
            switch (refused)
            {
                case ThreadCommands.ArchiveRefusal.MayNot: return Err(403, "Only whoever started this thread, whoever answers for its agents or a project lead can archive it.");
                case ThreadCommands.ArchiveRefusal.Busy: return Err(409, "An agent is still working here or waiting for an answer. Archive it once it's finished.");
                case ThreadCommands.ArchiveRefusal.ArchivedAlready: return Archived();
            }
            await runner.CatchUpAsync();          // the list a browser asks for next has it under Archived (browsers hear ThreadArchived live)
            using var c2 = db.Open();
            return Results.Ok(ThreadList.Of(c2, id));
        });

        // Off the record (memory, slice 3): whoever started the thread or a lead turns memory off for it ({off: true}) or back on. 403 for anyone
        // else, 409 once it's archived; asking for what it already is changes nothing.
        authed.MapPut("/threads/{id:long}/off-the-record", async (long id, OffTheRecordBody b, HttpContext ctx, Db db, IEventStore store, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
            }
            OffTheRecord.Refusal? refused = null;
            store.Append(dc =>
            {
                var batch = new Batch();
                refused = OffTheRecord.Set(dc, batch, id, b.Off, me);
                return batch.Events;
            });
            switch (refused)
            {
                case OffTheRecord.Refusal.MayNot: return Err(403, "Only whoever started this thread or a project lead can take it off the record.");
                case OffTheRecord.Refusal.Archived: return Archived();
            }
            await runner.CatchUpAsync();
            using var c2 = db.Open();
            return Results.Ok(ThreadList.Of(c2, id));
        });

        // Continue in a new thread (thread archive): nobody posts in an archived thread, so anyone who may post in its channel continues it there.
        // The body is posted in the same channel as the caller, through the ordinary Post (the mention policy gives its agents the work), and opens
        // a thread that continues the archived one: it quotes its outcome and works on its branch. 404 unless the caller sees the thread, 409 for a
        // thread that isn't archived (reply in it instead).
        authed.MapPost("/threads/{id:long}/continue", async (long id, ContinueBody b, HttpContext ctx, Db db, Dispatcher d) =>
        {
            var me = Me(ctx);
            var body = (b.Body ?? "").Trim();
            var clientId = string.IsNullOrWhiteSpace(b.ClientId) ? null : b.ClientId;
            long channel;
            Dispatcher.ForumPost? forum = null;
            using (var c = db.Open())
            {
                var t = c.QueryFirstOrDefault<(long ChannelId, long? ArchivedAt)>("SELECT channel_id, archived_at FROM threads WHERE root_id=@id", new { id });
                if (t.ChannelId == 0 || !Access.CanSee(c, t.ChannelId, me)) return Err(404, "No such thread.");
                if (t.ArchivedAt is null) return Err(409, "This thread isn't archived: reply in it instead.");
                if (body.Length == 0) return Err(400, "Write something first.");
                if (body.Length > 8000) return Err(400, "That's too long (8,000 characters at most).");
                if (clientId is { Length: > 64 }) return Err(400, "That message's id is too long.");
                channel = t.ChannelId;
                // in a forum every post is a titled, tagged thread: this one is titled by its first words and keeps the archived thread's tags
                if (Q.Channel(c, channel) is { Kind: "forum" }) forum = new Dispatcher.ForumPost(ThreadList.AutoTitle(body), Forums.TagsOf(c, id));
            }
            var postId = await d.Post(me, channel, null, body, clientId: clientId, forum: forum, continues: id);
            if (postId is null) return Err(409, "That message was already sent somewhere else.");
            using var c2 = db.Open();
            if (Q.Post(c2, postId.Value) is null) return Err(410, "That message was deleted.");
            return Results.Ok(Q.FullPostDto(c2, postId.Value));
        });

        // anyone who may post in the thread may rename it; a thread always has a title, so an empty one is refused
        authed.MapPut("/threads/{id:long}/title", (long id, ThreadTitleBody b, HttpContext ctx, Db db, IEventStore store) =>
        {
            var me = Me(ctx);
            var title = System.Text.RegularExpressions.Regex.Replace(b.Title ?? "", @"\s+", " ").Trim();
            using (var c = db.Open())
            {
                var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
                if (!ThreadList.CanRename(c, id, me)) return Err(403, "Only people who can post in this thread can rename it.");
                if (title.Length == 0) return Err(400, "A thread needs a title.");
                if (title.Length > 120) return Err(400, "That's too long (120 characters at most).");
            }
            using (var c = db.Open())
                store.Append(new[] { new NewEvent($"thread-{id}", "ThreadRenamed", new { threadId = id, channelId = c.ExecuteScalar<long>("SELECT channel_id FROM threads WHERE root_id=@id", new { id }), title }, me) });
            using var c2 = db.Open();
            return Results.Ok(ThreadList.Of(c2, id));
        });

        // a person opened a thread: its replies so far are read. Markers only move forward; an event is written only when something is new.
        authed.MapPost("/threads/{id:long}/read", async (long id, HttpContext ctx, Db db, IEventStore store, ProjectionRunner runner) =>
        {
            var me = Me(ctx);
            using (var c = db.Open())
            {
                var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@id", new { id });
                if (channel is null || !Access.CanSee(c, channel.Value, me)) return Err(404, "No such thread.");
            }
            long latest = 0;
            store.Append(d =>
            {
                latest = d.Scalar<long?>("SELECT MAX(position) FROM posts WHERE thread_id=@id AND kind='text' AND deleted=0", new { id }) ?? 0;
                var marker = d.Scalar<long?>("SELECT MAX(json_extract(data,'$.position')) FROM events WHERE stream_id=@s AND type='ThreadRead' AND json_extract(data,'$.threadId')=@id", new { s = $"person-{me}", id }) ?? 0;
                return latest > marker ? new[] { new NewEvent($"person-{me}", "ThreadRead", new { threadId = id, position = latest }, me) } : Array.Empty<NewEvent>();
            });
            await runner.CatchUpAsync();          // the list a browser asks for next includes this
            return Results.Ok(new { position = latest });
        });
    }
}
