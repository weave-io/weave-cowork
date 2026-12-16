using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Threads as the channel list and "All threads" show them (docs/build/brief-8.md): a title, the agents in it, who started it, where its work
/// stands and when something last happened in it. Read from the thread projection at read time, like <see cref="ThreadStatus"/>, so it can't drift.
/// </summary>
public static class ThreadList
{
    /// <summary>How many threads a channel shows in the list before "All threads".</summary>
    public const int Shown = 5;
    /// <summary>A done thread leaves the list a day after it was resolved, unless it has replies the person hasn't read.</summary>
    public const long DoneShownMs = 24 * 60 * 60 * 1000;

    public sealed record Agent(long Id, string Handle, string DisplayName);
    /// <summary>A thread's end: when, by whom (null: CoWork) and why ("person"; the timers' "done", "quiet"); for a timer, after how long in
    /// seconds (its rule's time: "Archived 7 days after it was done.").</summary>
    public sealed record Archived(long At, long? By, string Why, long? After = null);
    /// <summary>Off the record (memory, slice 3): since when, and who turned memory off for the thread.</summary>
    public sealed record OffRecord(long At, long By);
    /// <summary>The archived thread a thread continues (Continue in a new thread), as its "Continues" card quotes it: its title, its outcome's
    /// title and summary if it was done, and its branch if it had one.</summary>
    public sealed record ContinuesFrom(long RootId, string Title, string? Outcome, string? Summary, string? Branch, bool Archived);
    /// <summary>A thread that continues this archived one: "Continued in …".</summary>
    public sealed record ContinuedIn(long RootId, string Title);
    /// <param name="ArchivesAt">A done thread's: when it is archived unless someone replies (when it was resolved, plus the setting "Archive a
    /// done thread after").</param>
    /// <param name="Continues">The archived thread this one continues, or null.</param>
    /// <param name="ContinuedInThreads">An archived thread's: the threads that continue it, oldest first.</param>
    public sealed record Summary(long RootId, long ChannelId, string Title, string TitleFrom, long StartedBy, IReadOnlyList<Agent> Agents,
        ThreadStatus.Status? Status, long LastAt, long CreatedAt, int Replies, long? ResolvedAt, int Unread, IReadOnlyList<string>? Tags = null,
        [property: System.Text.Json.Serialization.JsonPropertyName("archived")] Archived? ArchivedAs = null, long? ArchivesAt = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] OffRecord? OffTheRecord = null,
        ContinuesFrom? Continues = null, [property: System.Text.Json.Serialization.JsonPropertyName("continuedIn")] IReadOnlyList<ContinuedIn>? ContinuedInThreads = null);

    sealed class Row
    {
        public long RootId { get; set; } public long ChannelId { get; set; } public long StartedBy { get; set; }
        public string? Title { get; set; } public long? TitledAt { get; set; } public long? ResolvedPost { get; set; } public long? ResolvedAt { get; set; }
        public long? LastAt { get; set; } public string? Body { get; set; } public long CreatedAt { get; set; }
        public long? ArchivedAt { get; set; } public long? ArchivedBy { get; set; } public string? ArchivedWhy { get; set; } public long? ArchivedAfter { get; set; }
        public long? OffRecordAt { get; set; } public long? OffRecordBy { get; set; }
        public long? Continues { get; set; }
    }

    const string Select = @"SELECT t.root_id, t.channel_id, t.started_by, t.title, t.titled_at, t.resolved_post, t.resolved_at, t.last_at, p.body, p.created_at,
        t.archived_at, t.archived_by, t.archived_why, t.archived_after, t.off_record_at, t.off_record_by, t.continues
        FROM threads t JOIN posts p ON p.id = t.root_id AND p.deleted = 0";

    static readonly Regex MentionRx = new(@"(?<![\w@])@[a-zA-Z0-9][a-zA-Z0-9_-]*", RegexOptions.Compiled);
    static readonly Regex Space = new(@"\s+", RegexOptions.Compiled);

    /// <summary>The first words of the opening post as it reads (<see cref="PlainText"/>: no markdown marks), without its @mentions: at most 8
    /// words and about 60 characters, with "…" when cut. Made when the title is read, so every thread's, however old, reads the same way.</summary>
    public static string AutoTitle(string? body)
    {
        var text = Space.Replace(MentionRx.Replace(PlainText.OfMarkdown(body ?? ""), " "), " ").Trim().TrimStart(',', ':', ';', '.', '-', '–', '—', ' ');
        if (text.Length == 0) return "Untitled thread";
        var words = text.Split(' ');
        var title = "";
        var cut = false;
        foreach (var (w, i) in words.Select((w, i) => (w, i)))
        {
            if (i == 8 || (title.Length > 0 && title.Length + 1 + w.Length > 60)) { cut = true; break; }
            title = title.Length == 0 ? w : title + " " + w;
        }
        if (title.Length > 60) { title = title[..59]; cut = true; }
        title = title.TrimEnd(',', ':', ';', '-', '–', '—');
        if (cut) title = title.TrimEnd('.', '?', '!') + "…";
        return char.ToUpperInvariant(title[0]) + title[1..];
    }

    /// <summary>The title: the name someone gave it; until anyone does, the title of the outcome an agent resolved it with; until then, the first
    /// words of its opening post. Returns the title and where it came from (renamed, outcome, words).</summary>
    static (string Title, string From) TitleOf(SqliteConnection c, Row r) =>
        r.Title is { Length: > 0 } title ? (title, r.TitledAt is null ? "outcome" : "renamed") : (AutoTitle(r.Body), "words");

    /// <summary>A thread's title, for where only the title is shown (the post's "N replies" chip, search), or null if there's no such thread.</summary>
    public static string? TitleFor(SqliteConnection c, long rootId) =>
        c.QueryFirstOrDefault<Row>(Select + " WHERE t.root_id=@rootId", new { rootId }) is { } r ? TitleOf(c, r).Title : null;

    static Summary Build(SqliteConnection c, Row r, int unread)
    {
        var (title, from) = TitleOf(c, r);
        var agents = c.Query<Agent>("SELECT m.id, m.handle, m.display_name FROM thread_agents ta JOIN members m ON m.id = ta.agent_id WHERE ta.thread_id=@t ORDER BY m.handle", new { t = r.RootId }).ToList();
        var replies = c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE thread_id=@t AND kind='text' AND deleted=0", new { t = r.RootId });
        var tags = Forums.TagsOf(c, r.RootId);
        var archived = r.ArchivedAt is { } at ? new Archived(at, r.ArchivedBy, r.ArchivedWhy ?? "person", r.ArchivedAfter) : null;
        var archivesAt = archived is null && r.ResolvedPost is not null && r.ResolvedAt is { } resolved ? resolved + ArchiveTimers.DoneSeconds(c) * 1000L : (long?)null;
        return new Summary(r.RootId, r.ChannelId, title, from, r.StartedBy, agents, ThreadStatus.Of(c, r.RootId), r.LastAt ?? r.CreatedAt, r.CreatedAt, replies, r.ResolvedAt, unread,
            tags.Count > 0 ? tags : null, archived, archivesAt, r.OffRecordAt is { } off ? new OffRecord(off, r.OffRecordBy ?? 0) : null, r.Continues is { } continues ? ContinuesOf(c, continues) : null,
            archived is null ? null : c.Query<Row>(Select + " WHERE t.continues=@root ORDER BY t.root_id", new { root = r.RootId }).Select(n => new ContinuedIn(n.RootId, TitleOf(c, n).Title)).ToList());
    }

    /// <summary>What a thread's "Continues" card quotes of the archived thread: its title, its outcome (title and summary) if it was done, and its
    /// branch: the one its outcome names, or else the one its sandbox or its agent's workspace was on.</summary>
    static ContinuesFrom? ContinuesOf(SqliteConnection c, long root)
    {
        if (c.QueryFirstOrDefault<Row>(Select + " WHERE t.root_id=@root", new { root }) is not { } r) return null;
        var outcome = r.ResolvedPost is { } post
            ? c.QueryFirstOrDefault<(string? Title, string? Summary, string? Branch)>("SELECT json_extract(meta,'$.title'), json_extract(meta,'$.summary'), json_extract(meta,'$.branch.name') FROM posts WHERE id=@post", new { post })
            : default;
        var branch = outcome.Branch ?? c.ExecuteScalar<string?>(@"SELECT branch FROM sandboxes WHERE thread_id=@root AND branch IS NOT NULL
            UNION ALL SELECT branch FROM thread_agents WHERE thread_id=@root AND branch IS NOT NULL LIMIT 1", new { root });
        return new ContinuesFrom(r.RootId, TitleOf(c, r).Title, outcome.Title, outcome.Summary, branch, r.ArchivedAt is not null);
    }

    /// <summary>One thread, as everyone sees it (no unread count: that is each person's own).</summary>
    public static Summary? Of(SqliteConnection c, long rootId) =>
        c.QueryFirstOrDefault<Row>(Select + " WHERE t.root_id=@rootId", new { rootId }) is { } r ? Build(c, r, 0) : null;

    /// <summary>Replies in threads by someone else that this person hasn't read: after what they read of the thread (opening it, or writing in it),
    /// when they were added to its channel, when they joined, and when the unread view began. Per thread.</summary>
    public static Dictionary<long, int> Unread(SqliteConnection c, long me, long? threadId = null) =>
        c.Query<(long Thread, int N)>(@"SELECT r.thread_id, COUNT(*) FROM unread_replies r
            WHERE r.author_id<>@me" + (threadId is null ? "" : " AND r.thread_id=@threadId") + @" AND r.position > MAX(
              COALESCE((SELECT position FROM unread_thread_markers WHERE person_id=@me AND thread_id=r.thread_id), 0),
              COALESCE((SELECT position FROM unread_joined WHERE person_id=@me AND channel_id=r.channel_id), 0),
              COALESCE((SELECT position FROM unread_markers WHERE person_id=@me AND channel_id=0), 0),
              COALESCE((SELECT value FROM unread_settings WHERE key='baseline'), 0))
            GROUP BY r.thread_id", new { me, threadId }).ToDictionary(x => x.Thread, x => x.N);

    /// <summary>Whether a thread belongs in the channel list: open, or done less than a day ago, or with replies the person hasn't read.</summary>
    public static bool Listed(Summary s, long now) =>
        s.Status?.State != "done" || now - (s.ResolvedAt ?? s.LastAt) < DoneShownMs || s.Unread > 0;

    /// <param name="Archived">How many of its threads are archived: the list's "Archived" row, which opens them.</param>
    public sealed record ChannelThreads(long ChannelId, int Total, IReadOnlyList<Summary> Threads, int Archived = 0);

    /// <summary>The channel list's threads for a person: for each channel they see, the most recently active threads that belong in the list (at
    /// most <see cref="Shown"/>), how many threads the channel has in all and how many are archived (an archived thread is never in the list).</summary>
    public static List<ChannelThreads> Sidebar(SqliteConnection c, long me, long now)
    {
        var visible = Access.VisibleChannelIds(c, me).ToHashSet();
        var unread = Unread(c, me);
        var rows = c.Query<Row>(Select + " ORDER BY COALESCE(t.last_position, p.position) DESC, t.root_id DESC").Where(r => visible.Contains(r.ChannelId)).ToList();
        var result = new List<ChannelThreads>();
        foreach (var all in rows.GroupBy(r => r.ChannelId))
        {
            var g = all.Where(r => r.ArchivedAt is null).ToList();
            var shown = new List<Summary>();
            foreach (var r in g)
            {
                if (shown.Count == Shown) break;
                var n = unread.GetValueOrDefault(r.RootId);
                // a done thread from more than a day ago with nothing unread: skip it without working out the rest
                if (r.ResolvedPost is not null && n == 0 && now - (r.ResolvedAt ?? 0) >= DoneShownMs && ThreadStatus.Of(c, r.RootId)?.State == "done") continue;
                var s = Build(c, r, n);
                if (Listed(s, now)) shown.Add(s);
            }
            result.Add(new ChannelThreads(all.Key, g.Count, shown, all.Count() - g.Count));
        }
        return result;
    }

    /// <summary>Every thread in a channel that isn't archived, most recent activity first, for "All threads": open (not done), waiting (for this
    /// person), done, or all. With <paramref name="archived"/>, only its archived threads, most recently archived first.</summary>
    public static List<Summary> InChannel(SqliteConnection c, long channelId, long me, string? filter, bool archived = false)
    {
        var unread = Unread(c, me);
        if (archived)
            return c.Query<Row>(Select + " WHERE t.channel_id=@channelId AND t.archived_at IS NOT NULL ORDER BY t.archived_at DESC, t.root_id DESC", new { channelId })
                .Select(r => Build(c, r, unread.GetValueOrDefault(r.RootId))).ToList();
        var all = c.Query<Row>(Select + " WHERE t.channel_id=@channelId AND t.archived_at IS NULL ORDER BY COALESCE(t.last_position, p.position) DESC, t.root_id DESC", new { channelId })
            .Select(r => Build(c, r, unread.GetValueOrDefault(r.RootId)));
        return (filter switch
        {
            "open" => all.Where(s => s.Status?.State != "done"),
            "waiting" => all.Where(s => s.Status is { State: "waiting" } st && st.WaitingForId == me),
            "done" => all.Where(s => s.Status?.State == "done"),
            _ => all,
        }).ToList();
    }

    /// <summary>Who may rename a thread: anyone who may post in it, that is, a person who sees its channel.</summary>
    public static bool CanRename(SqliteConnection c, long rootId, long me)
    {
        var channel = c.ExecuteScalar<long?>("SELECT channel_id FROM threads WHERE root_id=@rootId", new { rootId });
        return channel is not null && Access.IsActivePerson(c, me) && Access.CanSee(c, channel.Value, me);
    }
}
