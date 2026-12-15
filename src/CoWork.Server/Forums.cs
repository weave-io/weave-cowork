using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Forum channels (Conversation; everyday conversation, slice 11). A forum is a channel of posts, each its own thread with a title and at
/// least one tag from the forum's list; a tag is a label on the thread (key "tag": ThreadLabelled, ThreadUnlabelled), so the forum lists and
/// filters by it. An agent may answer every new post first (the forum's "answered first by"): it gets each one as if it had been mentioned.
/// </summary>
public static partial class Forums
{
    public const string TagKey = "tag";
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,23}$")] private static partial Regex TagRx();

    /// <summary>A forum's tags as stored: lowercase, distinct, in the order given; null when one isn't a tag.</summary>
    public static string[]? Normalise(IEnumerable<string>? tags)
    {
        var list = (tags ?? []).Select(t => t.Trim().TrimStart('#').ToLowerInvariant().Replace(' ', '-')).Where(t => t.Length > 0).Distinct().ToArray();
        return list.Length > 20 || list.Any(t => !TagRx().IsMatch(t)) ? null : list;
    }

    public static IReadOnlyList<string> TagsOf(SqliteConnection c, long threadId) =>
        c.Query<string>("SELECT value FROM thread_labels WHERE thread_id=@threadId AND key=@k ORDER BY set_at, value", new { threadId, k = TagKey }).ToList();

    public static NewEvent Tagged(long threadId, long channelId, string tag, long by, int? causedBy = null) =>
        new($"thread-{threadId}", "ThreadLabelled", new { threadId, channelId, key = TagKey, value = tag }, by, CausedByIndex: causedBy);

    public static void Map(RouteGroupBuilder authed)
    {
        // anyone who sees a forum post may tag it, from the forum's list, or take a tag away (a post keeps at least one)
        authed.MapPut("/threads/{id:long}/tags/{tag}", (long id, string tag, HttpContext ctx, Db db, IEventStore store) => Tag(id, tag, true, AppHub.MemberId(ctx.User), db, store));
        authed.MapDelete("/threads/{id:long}/tags/{tag}", (long id, string tag, HttpContext ctx, Db db, IEventStore store) => Tag(id, tag, false, AppHub.MemberId(ctx.User), db, store));
    }

    static IResult Tag(long threadId, string tag, bool add, long me, Db db, IEventStore store)
    {
        using var c = db.Open();
        var forum = ForumOf(c, threadId);
        if (forum is null || !Access.CanSee(c, forum.Id, me)) return Results.Json(new { error = "No such forum post." }, statusCode: 404);
        if (Refuse(c, forum, threadId, tag, add) is { } why) return Results.Json(new { error = why }, statusCode: 400);
        var on = TagsOf(c, threadId).Contains(tag);
        if (add != on) store.Append([add ? Tagged(threadId, forum.Id, tag, me) : new NewEvent($"thread-{threadId}", "ThreadUnlabelled", new { threadId, channelId = forum.Id, key = TagKey, value = tag }, me)]);
        return Results.Ok(new { tags = TagsOf(c, threadId) });
    }

    /// <summary>Why this tag can't be added to or taken from this forum post, or null.</summary>
    static string? Refuse(SqliteConnection c, ChannelRow forum, long threadId, string tag, bool add) =>
        !forum.Tags.Contains(tag) ? $"#{forum.Name} has no tag \"{tag}\"." : !add && TagsOf(c, threadId) is { Count: 1 } only && only[0] == tag ? "A post keeps at least one tag." : null;

    /// <summary>The forum a thread is a post of, or null.</summary>
    public static ChannelRow? ForumOf(SqliteConnection c, long threadId) =>
        c.QueryFirstOrDefault<ChannelRow>("SELECT ch.* FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@threadId AND ch.kind='forum'", new { threadId });

    // ---- cowork_tag_post: an agent tags the forum post it works on, from the forum's list ----

    public const string ToolName = "cowork_tag_post";

    public static JsonObject ToolDefinition() => new()
    {
        ["name"] = ToolName,
        ["description"] = "In a forum post's thread, add a tag from the forum's list to the post, so people can find it by topic. It says the forum's tags if the one you give isn't one.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject { ["tag"] = new JsonObject { ["type"] = "string", ["description"] = "One of the forum's tags, like refunds." } },
            ["required"] = new JsonArray("tag"),
        },
    };

    public static (string, bool, object) TagTool(Db db, IEventStore store, Mcp.Caller who, JsonObject args)
    {
        using var c = db.Open();
        var forum = ForumOf(c, who.ThreadId);
        if (forum is null) return ($"Thread {who.ThreadId} isn't a forum post, so it has no tags.", true, new { });
        var tag = ((string?)args["tag"])?.Trim().TrimStart('#').ToLowerInvariant() ?? "";
        if (!forum.Tags.Contains(tag)) return ($"#{forum.Name} has no tag \"{tag}\". Its tags: {string.Join(", ", forum.Tags)}.", true, new { tags = forum.Tags });
        if (!TagsOf(c, who.ThreadId).Contains(tag)) store.Append([Tagged(who.ThreadId, forum.Id, tag, who.AgentId)]);
        return ($"Post {who.ThreadId} is tagged {string.Join(", ", TagsOf(c, who.ThreadId))}.", false, new { tags = TagsOf(c, who.ThreadId) });
    }
}
