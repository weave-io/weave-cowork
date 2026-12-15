namespace CoWork.Server;

/// <summary>Who a personal agent takes work from in a direct or group message besides its owner (everyday conversation, slice 7), inline:
/// DirectAgentAllowed in the conversation's channel stream.</summary>
public sealed class DirectProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        if (e.Type == "DirectAgentAllowed")
            x.Execute("INSERT OR IGNORE INTO direct_allowed(channel_id, agent_id, person_id, allowed_by) VALUES (@ch,@a,@p,@by)",
                new { ch = e.Long("channelId"), a = e.Long("agentId"), p = e.Long("personId"), by = e.ActorId });
    }
}
