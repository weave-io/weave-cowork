namespace CoWork.Server;

/// <summary>
/// Off the record (Conversation; memory, slice 3): whoever started a thread, or a lead of its channel's project, turns memory off for it
/// (ThreadOffTheRecord in thread-{root}) or back on (ThreadOnTheRecord). While it's off, Remember keeps nothing new from the thread, whoever asks;
/// agents still start with what they knew. Not for an archived thread, which takes nothing new anyway.
/// </summary>
public static class OffTheRecord
{
    /// <summary>Why it was refused: the caller may not, the thread is archived, or it already is as asked.</summary>
    public enum Refusal { MayNot, Archived, AlreadySo }

    /// <summary>Who took the thread off the record, or null while it's on the record.</summary>
    public static long? Who(IDecisionContext ctx, long thread) =>
        ctx.Scalar<long?>("SELECT off_record_by FROM threads WHERE root_id=@thread AND off_record_at IS NOT NULL", new { thread });

    /// <summary>Whoever started the thread, or a lead of its channel's project; a person, never an agent.</summary>
    public static bool May(IDecisionContext ctx, long thread, long me)
    {
        var t = ctx.Query<(long StartedBy, long ChannelId)>("SELECT started_by, channel_id FROM threads WHERE root_id=@thread", new { thread }).FirstOrDefault();
        if (t.ChannelId == 0 || ctx.Scalar<string?>("SELECT kind FROM members WHERE id=@me AND removed=0", new { me }) != "person") return false;
        return t.StartedBy == me || ctx.Scalar<int>(@"SELECT COUNT(*) FROM project_members pm JOIN channels ch ON ch.project_id=pm.project_id
            WHERE ch.id=@ch AND pm.member_id=@me AND pm.role='lead'", new { ch = t.ChannelId, me }) > 0;
    }

    /// <summary>Off the record (<paramref name="off"/>) or back on: ThreadOffTheRecord or ThreadOnTheRecord, by <paramref name="by"/>.</summary>
    public static Refusal? Set(IDecisionContext ctx, Batch batch, long thread, bool off, long by)
    {
        if (!May(ctx, thread, by)) return Refusal.MayNot;
        if (ThreadCommands.IsArchived(ctx, thread)) return Refusal.Archived;
        if ((Who(ctx, thread) is not null) == off) return Refusal.AlreadySo;
        var channelId = ctx.Scalar<long>("SELECT channel_id FROM threads WHERE root_id=@thread", new { thread });
        batch.Add(new NewEvent($"thread-{thread}", off ? "ThreadOffTheRecord" : "ThreadOnTheRecord", new { threadId = thread, channelId }, by));
        return null;
    }
}
