using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// What an agent may read from one thread (Agents; privacy, 16 December 2026): anyone who can talk to an agent can ask it what it has read, so
/// its read tools (cowork_read_channel, cowork_search, cowork_catalogue_search, cowork_canvas_read, cowork_doc_read) reach only channels it takes
/// part in (channel_audience) that every person who can talk to it there or read it (<see cref="WhoCanTalkOrRead"/>: who can talk to it, and
/// everyone who sees the thread, who reads what it writes) may see (<see cref="Access.SeesChannel"/>).
/// <list type="bullet">
/// <item>In a shared thread: what all of them may see, so nobody reads through an agent what they couldn't read themselves, even when only its
/// owner can talk to it.</item>
/// <item>In a direct message, or a side conversation (a thread in one): what that one person may see, combined with what the agent may see. A
/// side conversation also reads the thread it's about while its person sees it (Mcp.SideConversationAbout).</item>
/// <item>Where nobody can talk to it or read it: only the thread's own channel.</item>
/// </list>
/// Computed on every call, never stored: who can talk to a thread changes as people join and leave channels.
/// </summary>
public static class AgentReads
{
    /// <summary>The one refusal for anything outside what it may read here, the same whether it exists or not.</summary>
    public static string Refusal(string what, string handle) =>
        $"{what} isn't available here: {handle} reads only channels everyone who can talk to it or read it in this thread may see.";

    /// <summary>The ids of the channels the agent may read from <paramref name="threadId"/>.</summary>
    public static IReadOnlySet<long> Channels(SqliteConnection c, long threadId, long agentId) => Channels(new ReadContext(c), threadId, agentId);

    /// <summary>The same, inside a decision: what Library's commands decide from (<see cref="Filing.Channels(IDecisionContext, long, long, RoundScope?)"/>), so they refuse exactly what the
    /// reads leave out.</summary>
    public static IReadOnlySet<long> Channels(IDecisionContext d, long threadId, long agentId)
    {
        var people = WhoCanTalkOrRead.For(d, threadId, agentId).People;
        if (people.Count == 0)
            return d.Query<long>(@"SELECT t.channel_id FROM threads t WHERE t.root_id=@threadId
                AND t.channel_id IN (SELECT channel_id FROM channel_audience WHERE member_id=@agentId)", new { threadId, agentId }).ToHashSet();
        return d.Query<long>(@"SELECT ch.id FROM channels ch WHERE ch.id IN (SELECT channel_id FROM channel_audience WHERE member_id=@agentId)
            AND NOT EXISTS (SELECT 1 FROM people px WHERE px.member_id IN @people AND NOT (" + Access.SeesChannel.Replace("@m", "px.member_id") + "))",
            new { agentId, people = people.ToArray() }).ToHashSet();
    }

    /// <summary>Whether the agent may read <paramref name="channelId"/> from <paramref name="threadId"/>.</summary>
    public static bool Reads(SqliteConnection c, long threadId, long agentId, long channelId) => Channels(c, threadId, agentId).Contains(channelId);

    /// <summary>The same, as a condition on a channel row <c>ch</c>, for search and the catalogue (their visibility).</summary>
    public static string Sql(SqliteConnection c, long threadId, long agentId) =>
        "ch.id IN (" + string.Join(',', Channels(c, threadId, agentId).DefaultIfEmpty(0)) + ")";
}
