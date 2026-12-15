using Dapper;
using Microsoft.AspNetCore.Routing;

namespace CoWork.Server;

public static partial class Api
{
    /// <summary>The most people a group message has besides whoever starts it.</summary>
    const int MostInAGroup = 8;

    /// <summary>
    /// Direct and group messages (Conversation; everyday conversation, slice 6): a conversation between members that isn't a channel to them,
    /// stored as a private channel of kind "direct" with no project and its members fixed. Starting one with the same people again opens the
    /// one there is. Nobody else sees it, admins included.
    /// </summary>
    static void MapDirect(RouteGroupBuilder authed)
    {
        authed.MapPost("/direct", async (DirectBody b, HttpContext ctx, Db db, Realtime rt, IEventStore store) =>
        {
            var me = Me(ctx);
            var others = (b.MemberIds ?? []).Where(id => id != me).Distinct().ToArray();
            if (others.Length == 0) return Err(400, "Pick someone to message.");
            if (others.Length > MostInAGroup) return Err(400, $"A group message has at most {MostInAGroup + 1} people.");
            using (var c = db.Open())
                foreach (var other in others)
                    if (Q.Member(c, other) is not { Removed: false } m || m.Kind != "person") return Err(400, "You can message people here; agents come next.");
            var everyone = others.Append(me).OrderBy(x => x).ToArray();
            long id = 0; var created = false;
            store.Append(d =>
            {
                created = false;
                // the conversation these people already have, if any: same people, nobody else
                id = d.Query<long>("SELECT id FROM channels WHERE kind='direct'").FirstOrDefault(ch =>
                    d.Query<long>("SELECT member_id FROM channel_members WHERE channel_id=@ch ORDER BY member_id", new { ch }).SequenceEqual(everyone));
                if (id != 0) return Array.Empty<NewEvent>();
                id = d.NextId("channels"); created = true;
                var evs = new List<NewEvent>
                {
                    new($"channel-{id}", "ChannelCreated", new { channelId = id, name = "dm-" + Guid.NewGuid().ToString("N")[..10], topic = "", isPrivate = true, kind = "direct", creatorId = me, projectId = (long?)null }, me),
                };
                foreach (var m in everyone) evs.Add(new NewEvent($"channel-{id}", "MemberAdded", new { channelId = id, memberId = m }, me, CausedByIndex: 0));
                return evs;
            });
            if (created) { foreach (var m in everyone) await rt.Refresh(m); await rt.ToAll("bootstrap-changed"); }
            return Results.Ok(new { id, created });
        });
    }
}
