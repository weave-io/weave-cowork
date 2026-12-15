using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

public static partial class Api
{
    /// <summary>Reactions (Conversation): anyone who can see a post may add an emoji to it, or take theirs away. Adding one twice, or taking away
    /// one that isn't there, records nothing.</summary>
    static void MapReactions(RouteGroupBuilder authed)
    {
        authed.MapPut("/posts/{id:long}/reactions/{emoji}", (long id, string emoji, HttpContext ctx, Db db, IEventStore store) => React(id, emoji, true, Me(ctx), db, store));
        authed.MapDelete("/posts/{id:long}/reactions/{emoji}", (long id, string emoji, HttpContext ctx, Db db, IEventStore store) => React(id, emoji, false, Me(ctx), db, store));
    }

    static IResult React(long id, string emoji, bool add, long me, Db db, IEventStore store)
    {
        if (!Reactions.IsEmoji(emoji)) return Err(400, "A reaction is one emoji.");
        PostRow? post;
        using (var c = db.Open())
        {
            post = Q.Post(c, id);
            if (post is null || !Access.CanSee(c, post.ChannelId, me)) return Err(404, "No such message.");
            if (!Reactions.Reactable.Contains(post.Kind)) return Err(400, "That can't take a reaction.");
        }
        var full = false;
        store.Append(ctx =>
        {
            full = false;
            var mine = ctx.Scalar<int>("SELECT COUNT(*) FROM reactions WHERE post_id=@id AND member_id=@me AND emoji=@emoji", new { id, me, emoji }) > 0;
            if (add == mine) return Array.Empty<NewEvent>();
            if (add && ctx.Scalar<int>("SELECT COUNT(DISTINCT emoji) FROM reactions WHERE post_id=@id AND emoji<>@emoji", new { id, emoji }) >= Reactions.MostPerPost
                && ctx.Scalar<int>("SELECT COUNT(*) FROM reactions WHERE post_id=@id AND emoji=@emoji", new { id, emoji }) == 0)
            { full = true; return Array.Empty<NewEvent>(); }
            return [add ? Reactions.Added(post, me, emoji)
                : new NewEvent(Q.StreamOf(post), "ReactionRemoved", new { postId = post.Id, channelId = post.ChannelId, threadId = post.ThreadId, emoji }, me)];
        });
        if (full) return Err(400, $"That message has as many kinds of reaction as it can take ({Reactions.MostPerPost}).");
        using var c2 = db.Open();
        return Results.Ok(new { reactions = Reactions.Of(c2, [id]).GetValueOrDefault(id) ?? [] });
    }
}
