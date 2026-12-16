namespace CoWork.Server;

/// <summary>
/// Where the log's meaning changed (<c>log_eras</c>, written by the migration that changed it, and kept by a rebuild): events stored up to
/// <c>through_position</c> were stored under an older rule, which the projections keep for them, so an old stream projects as it did.
/// </summary>
public static class LogEras
{
    /// <summary>Whether <paramref name="e"/> (a MessageDelivered or a TaskTookReply) was stored when a reply to a done thread reopened it with no
    /// event, before Take reply recorded ThreadReopened (16 December 2026).</summary>
    public static bool RepliesReopenedInProjections(ProjectionContext x, StoredEvent e) =>
        e.Position <= (x.Scalar<long?>("SELECT through_position FROM log_eras WHERE name='replies reopened in projections'") ?? 0);
}
