using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>Whom a filing round files for: a project's public channels (<c>public</c>), or one private channel the librarian is in (<c>channel</c>).
/// In a round's thread the librarian's tools read and file only within it, so nothing of another audience's reaches the thread.</summary>
public sealed record RoundScope(long ProjectId, string Audience, long ChannelId)
{
    public const string Public = "public", Channel = "channel";

    /// <summary>The scope as a condition on a channel <c>ch</c>, to add to a reader's visibility.</summary>
    public string Sql => Audience == Public
        ? $"(ch.project_id={ProjectId} AND ch.is_private=0 AND ch.kind NOT IN ('direct','library'))"
        : $"(ch.id={ChannelId})";

    /// <summary>Whether channel <paramref name="channelId"/> is in the scope.</summary>
    public bool Holds(IDecisionContext d, long channelId) =>
        d.Scalar<int>($"SELECT COUNT(*) FROM channels ch WHERE ch.id=@channelId AND {Sql}", new { channelId }) > 0;
}

/// <summary>An audience with sources waiting and no round open: what the filing rounds' automation works through.</summary>
public sealed class AudienceWaiting
{
    public long ProjectId { get; set; }
    public long? ChannelId { get; set; }          // null: the project's public channels
    public long HolderId { get; set; }
    public int Waiting { get; set; }
}

/// <summary>
/// Filing rounds (docs/build/library.md, decided 16 December 2026): every hour, for each audience whose sources wait in the filing queue and that has
/// no round open, CoWork gives the role holder a round. A project's public channels share one audience, whose round thread is in the project's
/// library channel (kind <c>library</c>, public in the project and kept out of the sidebar, so its members read it from the Filing tab); each private
/// channel the librarian is in is an audience of its own, whose round thread is in that channel, so exactly its members see it. A round files only
/// its own audience's sources. One round per audience is open at a time: from FilingRoundStarted until its first turn ends or its thread is
/// resolved or archived. Nobody starts a round's thread, so the project's leads answer for the librarian in it.
/// </summary>
public static class FilingRounds
{
    /// <summary>How long a round that never got going (its task refused, its sandbox never started) keeps its audience from another.</summary>
    public const long StaleMs = 6 * 3600 * 1000L;

    // ---- the inline view (LibraryProjection) ----

    public static void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "LibraryChannelOpened":
            {
                var member = e.Long("memberId");
                // the library's own member row, as an automation's: what a round's opening post is written by (Identity's members: crossings.c4)
                x.Execute("INSERT OR IGNORE INTO members(id, kind, handle, display_name, created_at) VALUES (@member,'library',@handle,@name,@at)",
                    new { member, handle = $"library-{e.Long("projectId")}", name = e.Str("name"), at = e.OccurredAt });
                x.Execute("INSERT OR REPLACE INTO library_channels(project_id, channel_id, member_id) VALUES (@p,@c,@member)", new { p = e.Long("projectId"), c = e.Long("channelId"), member });
                break;
            }
            case "FilingRoundStarted":
                x.Execute(@"INSERT OR IGNORE INTO filing_rounds(thread_id, project_id, channel_id, audience, agent_id, sources, started_at, position)
                            VALUES (@t,@p,@c,@audience,@agent,@sources,@at,@pos)",
                    new { t = e.Long("threadId"), p = e.Long("projectId"), c = e.Long("channelId"), audience = e.Str("audience"), agent = e.Long("agentId"),
                        sources = e.Data.GetProperty("sources").GetRawText(), at = e.OccurredAt, pos = e.Position });
                break;
            // a round is over once the librarian's first turn in it ends, or its thread is resolved or archived
            case "TurnEnded":
            case "TurnFailed":
            case "ThreadResolved":
            case "ThreadArchived":
            {
                var t = e.Type == "ThreadArchived" ? e.Long("threadId") : ThreadProjection.ThreadOf(e);
                if (t != 0) x.Execute("UPDATE filing_rounds SET ended_at=@at WHERE thread_id=@t AND ended_at IS NULL", new { t, at = e.OccurredAt });
                break;
            }
        }
    }

    // ---- reading it ----

    /// <summary>The scope of the round whose thread is <paramref name="threadId"/>, or null when it isn't a round's.</summary>
    public static RoundScope? ScopeOf(IDecisionContext d, long threadId) =>
        d.Query<(long ProjectId, string Audience, long ChannelId)>("SELECT project_id, audience, channel_id FROM filing_rounds WHERE thread_id=@threadId", new { threadId })
            .Select(r => new RoundScope(r.ProjectId, r.Audience, r.ChannelId)).FirstOrDefault();

    /// <summary>The automation's to-do at <paramref name="now"/>: each audience with sources waiting, in a project whose library is on and has a
    /// holder (a private channel only when the holder is in it), with no round open and none started in the last <paramref name="everyMs"/>.</summary>
    public static List<AudienceWaiting> Due(SqliteConnection c, long now, long everyMs) =>
        c.Query<AudienceWaiting>(@"SELECT * FROM (
                SELECT q.project_id, CASE WHEN ch.is_private=0 THEN NULL ELSE ch.id END AS channel_id, l.holder_id, COUNT(*) AS waiting
                FROM filing_queue q JOIN channels ch ON ch.id = q.channel_id
                    JOIN libraries l ON l.project_id = q.project_id AND l.is_on = 1 AND l.holder_id IS NOT NULL
                WHERE q.state = 'waiting' AND ch.kind NOT IN ('direct','library')
                    AND (ch.is_private = 0 OR EXISTS (SELECT 1 FROM channel_members cm WHERE cm.channel_id = ch.id AND cm.member_id = l.holder_id))
                GROUP BY q.project_id, CASE WHEN ch.is_private=0 THEN NULL ELSE ch.id END) a
            WHERE NOT EXISTS (SELECT 1 FROM filing_rounds r WHERE r.project_id = a.project_id
                    AND (CASE WHEN a.channel_id IS NULL THEN r.audience = 'public' ELSE r.audience = 'channel' AND r.channel_id = a.channel_id END)
                    AND (r.started_at > @recent OR (r.ended_at IS NULL AND r.started_at > @stale)))
            ORDER BY a.project_id, a.channel_id", new { recent = now - everyMs, stale = now - StaleMs }).ToList();

    public sealed class RoundRow
    {
        public long ThreadId { get; set; }
        public long ChannelId { get; set; }
        public string ChannelName { get; set; } = "";
        public string Audience { get; set; } = "";
        public string Sources { get; set; } = "[]";
        public long StartedAt { get; set; }
        public long? EndedAt { get; set; }
    }

    /// <summary>A project's latest rounds that <paramref name="me"/> may see (their thread's channel), newest first.</summary>
    public static List<RoundRow> Latest(SqliteConnection c, long projectId, long me, string visibility, int limit = 10) =>
        c.Query<RoundRow>($@"SELECT r.thread_id, r.channel_id, ch.name AS channel_name, r.audience, r.sources, r.started_at, r.ended_at FROM filing_rounds r
            JOIN channels ch ON ch.id = r.channel_id WHERE r.project_id=@projectId AND {visibility} ORDER BY r.started_at DESC, r.thread_id DESC LIMIT @limit",
            new { projectId, m = me, limit }).ToList();

    // ---- Start filing round ----

    /// <summary>What Start filing round decided: the round's opening post and who holds the role, or why not.</summary>
    public sealed record Started(IReadOnlyList<NewEvent> Events, long PostId, long HolderId, string? Refused);

    /// <summary>
    /// Start filing round, for project <paramref name="projectId"/>'s public channels (<paramref name="channelId"/> null) or one private channel:
    /// refused unless the library is on and has a holder (in the channel, for a private one), something of that audience waits, and no round of it is
    /// open or started in the last <paramref name="everyMs"/>. The first round makes the project's library channel and the library's member row
    /// (LibraryChannelOpened, ChannelCreated of kind <c>library</c>). Then the library posts the round's opening (MessagePosted, as a run: it never
    /// triggers an automation) and FilingRoundStarted records its sources; Give work follows.
    /// </summary>
    public static Started Start(IDecisionContext d, long projectId, long? channelId, long now, long everyMs)
    {
        Started Refuse(string why) => new([], 0, 0, why);
        var library = d.Query<LibraryRow>("SELECT * FROM libraries WHERE project_id=@projectId", new { projectId }).FirstOrDefault();
        if (library is not { IsOn: true, HolderId: { } holder }) return Refuse("the library is off or has no librarian");
        var project = d.Scalar<string?>("SELECT name FROM projects WHERE id=@projectId", new { projectId }) ?? "The project";
        var audience = channelId is null ? RoundScope.Public : RoundScope.Channel;
        if (channelId is { } ch && d.Scalar<int>("SELECT COUNT(*) FROM channel_members WHERE channel_id=@ch AND member_id=@holder", new { ch, holder }) == 0)
            return Refuse("the librarian isn't in that channel");
        if (d.Scalar<int>(@"SELECT COUNT(*) FROM filing_rounds WHERE project_id=@projectId AND audience=@audience AND (@audience='public' OR channel_id=@channelId)
                AND (started_at > @recent OR (ended_at IS NULL AND started_at > @stale))", new { projectId, audience, channelId, recent = now - everyMs, stale = now - StaleMs }) > 0)
            return Refuse("a round of it is open, or one started within the hour");

        var scope = new RoundScope(projectId, audience, channelId ?? 0);
        var sources = d.Query<QueuedSource>($@"SELECT q.project_id, q.kind, q.ref_id, q.version, q.channel_id, ch.name AS channel_name, q.thread_id, q.title, q.name, q.how,
                q.finished_by, q.finished_at, q.card_id, q.drafted_by, q.state
            FROM filing_queue q JOIN channels ch ON ch.id = q.channel_id WHERE q.project_id=@projectId AND q.state='waiting' AND {scope.Sql} ORDER BY q.position", new { projectId }).ToList();
        if (sources.Count == 0) return Refuse("nothing of it waits");

        var events = new List<NewEvent>();
        var stream = Libraries.Stream(projectId);
        var home = d.Query<(long ChannelId, long MemberId)>("SELECT channel_id, member_id FROM library_channels WHERE project_id=@projectId", new { projectId }).FirstOrDefault();
        if (home.ChannelId == 0)
        {
            // the library's channel and member row, made with its first round
            home = (d.NextId("channels"), d.NextId("members"));
            var slug = string.Join('-', new string(project.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var name = $"{(slug.Length == 0 ? "project" : slug)}-library";
            if (d.Scalar<int>("SELECT COUNT(*) FROM channels WHERE name=@name", new { name }) > 0) name = $"{name}-{projectId}";
            events.Add(new(stream, "LibraryChannelOpened", new { projectId, channelId = home.ChannelId, memberId = home.MemberId, name = $"{project}'s library" }));
            events.Add(new($"channel-{home.ChannelId}", "ChannelCreated", new { channelId = home.ChannelId, name, topic = $"{project}'s filing rounds",
                isPrivate = false, kind = "library", creatorId = home.MemberId, projectId }, home.MemberId, CausedByIndex: 0));
        }
        var postIn = channelId ?? home.ChannelId;
        var postId = d.NextId("posts");
        var holderName = d.Scalar<string?>("SELECT display_name FROM members WHERE id=@holder", new { holder }) ?? "The librarian";
        var where = channelId is null ? $"{project}'s public channels" : $"#{sources[0].ChannelName}";
        var body = $"Filing round: {sources.Count} {(sources.Count == 1 ? "source waits" : "sources wait")} in {where}. {holderName} files {(sources.Count == 1 ? "it" : "them")} here"
            + (channelId is null ? "." : ", and only this channel's members see this thread.");
        var ids = sources.Select(s => s.CardId ?? s.Source).ToArray();
        var run = $"filing-round-{postId}";
        var batch = new Batch();
        foreach (var e in events) batch.Add(e);
        var posted = batch.Add(new($"channel-{postIn}", "MessagePosted", new
        {
            postId, channelId = postIn, body, mentions = Array.Empty<string>(),
            run,                                   // CoWork's own: it never triggers an automation, nor counts as a person speaking
            filingRound = new { projectId, audience, sources = ids },
        }, home.MemberId));
        batch.Posts[postId] = body;
        // Conversation's Open thread: the library starts the round's thread, so no one person answers for the librarian there: the leads do
        ThreadCommands.OpenThread(d, batch, postId, postIn, home.MemberId, causedByIndex: posted);
        batch.Add(new(stream, "FilingRoundStarted", new { projectId, threadId = postId, channelId = postIn, audience, sources = ids, agentId = holder }, CausedByIndex: posted));
        return new Started(batch.Events, postId, holder, null);
    }
}

/// <summary>
/// The filing rounds' automation: every minute it reads <see cref="FilingRounds.Due"/> and, for each audience in it, sends Start filing round and
/// then Agents' Give work for the project (no person) to the role holder, on the round's opening post. Every hour by default;
/// COWORK_FILING_ROUND_SECONDS changes it, for the live checks.
/// </summary>
public sealed class FilingRoundTimer(Db db, IEventStore store, Dispatcher dispatcher, Realtime rt, IConfiguration config, ILogger<FilingRoundTimer> log) : BackgroundService
{
    public const int DefaultEverySeconds = 3600;
    public long EveryMs { get; } = (int.TryParse(config["COWORK_FILING_ROUND_SECONDS"], out var s) && s > 0 ? s : DefaultEverySeconds) * 1000L;

    /// <summary>COWORK_FILING_ROUNDS=manual: nothing starts rounds by itself; whoever holds this calls <see cref="StartDue"/> (the server's tests).</summary>
    public bool Manual { get; } = config["COWORK_FILING_ROUNDS"] == "manual";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (Manual) return;
        var tick = TimeSpan.FromMilliseconds(Math.Clamp(EveryMs / 4, 5000, 60000));
        while (!stop.IsCancellationRequested)
        {
            try { await StartDue(Db.Now()); }
            catch (Exception e) { log.LogWarning(e, "filing rounds failed"); }
            try { await Task.Delay(tick, stop); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Starts a round for each audience due at <paramref name="now"/>; returns how many it started.</summary>
    public async Task<int> StartDue(long now)
    {
        List<AudienceWaiting> due;
        using (var c = db.Open()) due = FilingRounds.Due(c, now, EveryMs);
        var started = 0;
        foreach (var a in due)
        {
            FilingRounds.Started? s = null;
            var stored = store.Append(d => (s = FilingRounds.Start(d, a.ProjectId, a.ChannelId, now, EveryMs)).Events);
            if (s is not { Refused: null }) continue;
            if (stored.Any(e => e.Type == "LibraryChannelOpened")) await rt.ToAll("bootstrap-changed");      // the library channel and its author are new to browsers
            var cause = stored.FirstOrDefault(e => e.Type == "FilingRoundStarted")?.Position;
            var given = await dispatcher.GiveWork(s.PostId, s.HolderId, 0, new WorkCause(cause, $"filing-round-{s.PostId}"), forTheProject: true);
            if (given.Refused is { } why) log.LogWarning("the librarian {Agent} didn't take filing round {Thread}: {Why}", s.HolderId, s.PostId, why);
            started++;
        }
        return started;
    }
}
