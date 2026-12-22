using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

public static partial class Api
{
    static void MapPosts(RouteGroupBuilder authed)
    {
        authed.MapGet("/channels/{id:long}/posts", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!Access.CanSee(c, id, Me(ctx))) return Err(404, "No such channel.");
            var rows = c.Query<PostRow>(Q.PostSelect + " WHERE p.channel_id=@id AND p.thread_id IS NULL ORDER BY p.id DESC LIMIT 200", new { id }).Reverse().ToList();
            var reactions = Reactions.Of(c, rows.Select(p => p.Id));
            return Results.Ok(rows.Select(p => Q.PostDto(p, Q.ThreadAgentHandles(c, p.Id), p.HasThread ? ThreadStatus.Of(c, p.Id) : null, p.HasThread ? ThreadList.TitleFor(c, p.Id) : null,
                reactions.GetValueOrDefault(p.Id), p.HasThread ? AutomationRuns.ThreadStartedBy(c, p.Id) : null)));
        });

        authed.MapPost("/channels/{id:long}/posts", async (long id, PostBody b, HttpContext ctx, Db db, Dispatcher d, CanvasRegistry kinds) =>
        {
            var me = Me(ctx);                          // the author is the caller, never the body
            Dispatcher.Quote? quote = null;
            List<PostFile>? files = null;
            Dispatcher.ForumPost? forum = null;
            using (var c = db.Open())
            {
                if (!Access.CanSee(c, id, me)) return Err(404, "No such channel.");
                if (Q.Channel(c, id)!.Kind == "voice") return Err(400, "Voice channels have no posts.");
                var body = (b.Body ?? "").Trim();
                // files sent with it (slice 10): each one this person uploaded into this channel and hasn't sent yet
                if (b.FileIds is { Length: > 0 } ids)
                {
                    if (ids.Length > 10) return Err(400, "Ten files at most in one message.");
                    files = c.Query<PostFile>("SELECT id, name, size, type FROM files WHERE id IN @ids AND uploader_id=@me AND channel_id=@id", new { ids, me, id }).ToList();
                    var sentAlready = c.ExecuteScalar<int>("SELECT COUNT(*) FROM files WHERE id IN @ids AND post_id IS NOT NULL", new { ids });
                    if (files.Count != ids.Distinct().Count() || (sentAlready > 0 && b.ClientId is null)) return Err(400, "One of those files isn't yours to send here.");
                }
                // a new post in a forum (slice 11): a title, and at least one tag from the forum's list when it has some
                if (Q.Channel(c, id) is { Kind: "forum" } fch && b.ThreadId is null)
                {
                    var title = (b.Title ?? "").Trim();
                    if (title.Length == 0) return Err(400, "Give your post a title.");
                    if (title.Length > 120) return Err(400, "That title is too long (120 characters at most).");
                    var tags = Forums.Normalise(b.Tags) ?? [];
                    if (fch.Tags.Count > 0 && tags.Length == 0) return Err(400, $"Pick at least one tag: #{fch.Name} needs one.");
                    if (tags.FirstOrDefault(t => !fch.Tags.Contains(t)) is { } unknown) return Err(400, $"#{fch.Name} has no tag \"{unknown}\".");
                    forum = new Dispatcher.ForumPost(title, tags);
                    if (body.Length == 0) body = title;
                    b = b with { Body = body };
                }
                if (body.Length == 0 && files is not { Count: > 0 }) return Err(400, "Write something first.");
                if (body.Length > 8000) return Err(400, "That's too long (8,000 characters at most).");
                if (b.ClientId is { Length: > 64 }) return Err(400, "That message's id is too long.");
                if (b.ThreadId is not null)
                {
                    var root = Q.Post(c, b.ThreadId.Value);
                    if (root is null || root.ChannelId != id || root.ThreadId is not null) return Err(400, "That thread doesn't exist.");
                }
                if (b.Quote is { CanvasId: { } canvasId } cq)
                {
                    if (b.ThreadId is null || Canvases.Find(c, canvasId) is not { } cv || cv.ThreadId != b.ThreadId || !Quotable(c, kinds, cv, cq.Version)) return Err(400, "That canvas isn't in this thread.");
                    // when that version was made, and which named version it is, if it is one: what the quote says in place of a number
                    var at = cq.Version == 0 ? null : c.ExecuteScalar<long?>("SELECT occurred_at FROM events WHERE stream_id=@stream AND version=@v", new { stream = Canvases.Stream(canvasId), v = cq.Version });
                    var named = c.Query<(long Number, string Name)>("SELECT number, name FROM document_versions WHERE canvas_id=@canvasId AND version=@v", new { canvasId, v = cq.Version })
                        .Select(n => $"v{n.Number} · {n.Name}").FirstOrDefault();
                    // a whiteboard's selected parts: ids as the board gives them, each once
                    string[]? parts = null;
                    if (cq.Parts is { Length: > 0 } picked)
                    {
                        if (cv.Kind != WhiteboardCanvas.Id) return Err(400, "Only a whiteboard's parts can be quoted.");
                        if (picked.Length > Dispatcher.MaxQuotedParts || picked.Any(p => !BoardLines.IsId(p))) return Err(400, $"A reply quotes at most {Dispatcher.MaxQuotedParts} parts of a whiteboard, by their ids.");
                        parts = picked.Distinct().ToArray();
                    }
                    // Turn into a Diagram or a Plan (whiteboard slice 4): an ordinary mention, quoting the parts, saying what to make of them
                    if (cq.TurnInto is { } into)
                    {
                        if (!MadeFrom.Kinds.ContainsKey(into)) return Err(400, "A whiteboard's parts turn into a diagram or a plan.");
                        if (parts is null) return Err(400, "Select the parts to turn into it first.");
                    }
                    quote = new Dispatcher.Quote(null, cq.Version, cv.Title, null, canvasId, cv.Kind, at, named, parts, cq.TurnInto);
                }
                else if (b.Quote is { ArtifactId: { } artifactId } q)
                {
                    if (b.ThreadId is null || Artifacts.Quotable(c, b.ThreadId.Value, artifactId, q.Version) is not { } a) return Err(400, "That artifact isn't in this thread.");
                    quote = new Dispatcher.Quote(artifactId, q.Version, a.Title, a.Path);
                }
            }
            var clientId = string.IsNullOrWhiteSpace(b.ClientId) ? null : b.ClientId;
            long? postId;
            try { postId = await d.Post(me, id, b.ThreadId, (b.Body ?? "").Trim(), quote, clientId, files, forum); }
            catch (ThreadArchivedException) { return Archived(); }
            // the same client id for another channel or thread: a broken client, not a repeated send
            if (postId is null) return Err(409, "That message was already sent somewhere else.");
            using var c2 = db.Open();
            // sent again after someone deleted it: it isn't posted again, and the browser says why
            if (Q.Post(c2, postId.Value) is null) return Err(410, "That message was deleted.");
            return Results.Ok(Q.FullPostDto(c2, postId.Value));
        });

        authed.MapGet("/threads/{rootId:long}", (long rootId, HttpContext ctx, Db db, Dispatcher d) =>
        {
            using var c = db.Open();
            var root = Q.Post(c, rootId);
            if (root is null || root.ThreadId is not null || !Access.CanSee(c, root.ChannelId, Me(ctx))) return Err(404, "No such thread.");
            var rows = c.Query<PostRow>(Q.PostSelect + " WHERE p.thread_id=@rootId ORDER BY p.id", new { rootId }).ToList();
            var reactions = Reactions.Of(c, rows.Select(p => p.Id));
            var replies = rows.Select(p => Q.PostDto(p, reactions: reactions.GetValueOrDefault(p.Id))).ToList();
            var startedBy = c.ExecuteScalar<long?>("SELECT started_by FROM threads WHERE root_id=@rootId", new { rootId }) ?? Me(ctx);
            return Results.Ok(new { root = Q.FullPostDto(c, rootId), replies, agents = d.ThreadAgentStatus(rootId), startedBy,
                thread = ThreadList.Of(c, rootId), canRename = ThreadList.CanRename(c, rootId, Me(ctx)), canArchive = ThreadCommands.MayArchive(new ReadContext(c), rootId, Me(ctx)),
                canGoOffTheRecord = OffTheRecord.May(new ReadContext(c), rootId, Me(ctx)) });
        });

        // the post a cite names ("[post 221]"): where it is, who wrote it and when, never what it says. The same answer for one that isn't there and
        // one this person can't see, so a cite of a post in a private channel gives nothing away
        authed.MapGet("/posts/{id:long}", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            return Q.Post(c, id) is { } p && Access.CanSee(c, p.ChannelId, Me(ctx))
                ? Results.Ok(new { id = p.Id, channelId = p.ChannelId, threadId = p.ThreadId, authorId = p.AuthorId, createdAt = p.CreatedAt })
                : Err(404, "No such message.");
        });

        // edit a message (everyday conversation, slice 3): only its author, only a message; the agents it was given to are told unless tellAgents is false
        authed.MapPut("/posts/{id:long}", async (long id, EditBody b, HttpContext ctx, Db db, Dispatcher d) =>
        {
            var me = Me(ctx);
            var body = (b.Body ?? "").Trim();
            if (body.Length == 0) return Err(400, "Write something first. To take a message back, delete it.");
            if (body.Length > 8000) return Err(400, "That's too long (8,000 characters at most).");
            using (var c = db.Open())
                if (Q.Post(c, id) is not { } p || !Access.CanSee(c, p.ChannelId, me)) return Err(404, "No such message.");
            var error = await d.Edit(me, id, body, b.TellAgents != false);
            if (error == "forbidden") return Err(403, "Only its author can edit a message.");
            if (error == "kind") return Err(400, "Only messages can be edited.");
            if (error == "archived") return Archived();
            if (error is not null) return Err(404, "No such message.");
            using var c2 = db.Open();
            return Results.Ok(Q.FullPostDto(c2, id));
        });

        // a message's versions, oldest first: anyone who can see it can see what it said before (decided 15 December 2026)
        authed.MapGet("/posts/{id:long}/history", (long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (Q.Post(c, id) is not { } p || !Access.CanSee(c, p.ChannelId, Me(ctx))) return Err(404, "No such message.");
            var versions = c.Query<(string Type, string Data, long? ActorId, long OccurredAt)>(
                "SELECT type, data, actor_id, occurred_at FROM events WHERE type IN ('MessagePosted','MessageEdited') AND json_extract(data,'$.postId')=@id ORDER BY position", new { id })
                .Select(v =>
                {
                    var data = System.Text.Json.JsonDocument.Parse(v.Data).RootElement;
                    var told = v.Type == "MessageEdited" && data.TryGetProperty("toldAgentIds", out var t) ? t.EnumerateArray().Select(x => x.GetInt64()).ToArray() : [];
                    return new { edited = v.Type == "MessageEdited", body = data.TryGetProperty("body", out var bd) ? bd.GetString() : "", at = v.OccurredAt, by = v.ActorId, toldAgentIds = told };
                }).ToList();
            return Results.Ok(new { postId = id, versions });
        });

        // delete a message: the projections hide it, the events keep the fact. The author may, an admin may, an agent's owner may for its posts.
        authed.MapDelete("/posts/{id:long}", (long id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var (post, error) = Editable(db, id, Me(ctx));
            if (post is null) return error!;
            store.Append(new[] { new NewEvent(Q.StreamOf(post), "MessageDeleted", new { postId = id, channelId = post.ChannelId, threadId = post.ThreadId }, Me(ctx)) });
            return Results.Ok(new { ok = true });
        });

        // redact a message: its words are replaced, in the projections and in the events that hold them; the fact that it was said stays
        authed.MapPost("/posts/{id:long}/redact", (long id, HttpContext ctx, Db db, IEventStore store) =>
        {
            var (post, error) = Editable(db, id, Me(ctx));
            if (post is null) return error!;
            store.Append(new[] { new NewEvent(Q.StreamOf(post), "MessageRedacted", new { postId = id, channelId = post.ChannelId, threadId = post.ThreadId }, Me(ctx)) });
            return Results.Ok(new { ok = true });
        });

        // an agent's permission card: only its owner may answer
        authed.MapPost("/posts/{id:long}/answer", async (long id, AnswerBody b, HttpContext ctx, Dispatcher d) =>
        {
            var (ok, error) = await d.Answer(id, Me(ctx), b.OptionId);
            return ok ? Results.Ok(new { ok = true }) : Err(error == "forbidden" ? 403 : 400, error == "forbidden" ? "Only the agent's owner can answer this." : error!);
        });
    }

    /// <summary>Whether a reply may quote a canvas at <paramref name="version"/>: one of its versions (its stream's, as Canvas history and a
    /// document's named versions name them). A shared kind's version moves with every recorded batch of edits, so it's also quoted as it is
    /// now (0); a package's shared state has no versions to show (it's live), so only as it is now. The quote never shows the number: it says
    /// the named version, or when that version was made.</summary>
    static bool Quotable(Microsoft.Data.Sqlite.SqliteConnection c, CanvasRegistry kinds, CanvasRow canvas, int version) =>
        kinds.Find(canvas.Kind)?.Declaration.Shared == true
            ? version == 0 || canvas.Kind == DocumentCanvas.Id && version >= 1 && version <= canvas.Version
            : version >= 1 && version <= canvas.Version;

    /// <summary>The text post a caller may delete or redact (they can see its channel, and wrote it, own the agent that wrote it, or are an admin), or the error to send.</summary>
    static (PostRow? Post, IResult? Error) Editable(Db db, long id, long me)
    {
        using var c = db.Open();
        var p = Q.Post(c, id);
        if (p is null || !Access.CanSee(c, p.ChannelId, me)) return (null, Err(404, "No such message."));
        if (p.Kind != "text") return (null, Err(400, "Only messages can be deleted."));
        var owner = c.ExecuteScalar<long?>("SELECT owner_id FROM agents WHERE member_id=@a", new { a = p.AuthorId });
        if (p.AuthorId != me && owner != me && !Access.IsAdmin(c, me)) return (null, Err(403, "Only the author or an admin can do that."));
        return (p, null);
    }
}
