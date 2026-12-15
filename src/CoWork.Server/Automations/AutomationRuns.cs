using System.Text.RegularExpressions;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server;

/// <summary>A run as Run states keeps it (<c>automation_runs</c>).</summary>
public sealed class RunRow
{
    public string? Key { get; set; }
    public long? Joined { get; set; }
    public long AutomationId { get; set; }
    public long N { get; set; }
    public int Version { get; set; }
    public string State { get; set; } = "";
    public long? PostId { get; set; }
    public long? ThreadId { get; set; }
    public long? ForId { get; set; }
    public string Answers { get; set; } = "person";
    public long StartedAt { get; set; }
    public long? EndedAt { get; set; }
    public string? Why { get; set; }
}

/// <summary>
/// Automations' two automations, each working through a view and sending commands:
/// <list type="bullet">
/// <item>Start runs: each item of the Automation to-do → Start run: RunStarted in <c>run-{automation}-{n}</c>, with the version it runs, the
/// trigger post and who answers for it (the named person; the project's leads when it names them, or when that person has left the project).</item>
/// <item>Run steps: each running run's next step (Run states) → the command of the context it belongs to, recorded as StepSent and then StepDone
/// or StepFailed, and the run's end, RunFinished or RunFailed. "Give work": the run posts the step's instruction in the trigger post's thread as
/// the automation, then sends Agents' Give work on that post, for who answers, caused by the run. The instruction names the post; it never
/// pastes it (rule 3: agents pull context).</item>
/// </list>
/// </summary>
public sealed class AutomationRuns(Db db, IEventStore store, Dispatcher dispatcher, Realtime rt, TimeProvider time, ILogger<AutomationRuns> log)
{
    /// <summary>Now, by the automations' clock.</summary>
    public long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

    readonly SemaphoreSlim _one = new(1, 1);

    public static string Stream(long automationId, long n) => $"run-{automationId}-{n}";

    /// <summary>Works through the to-do and every running run, until there's nothing left to do. One at a time.</summary>
    public async Task Work()
    {
        await _one.WaitAsync();
        try
        {
            var changed = Tick();
            while (await StartNext()) changed = true;
            List<RunRow> running;
            using (var c = db.Open()) running = c.Query<RunRow>("SELECT * FROM automation_runs WHERE state='running' ORDER BY started_at, automation_id, n").ToList();
            foreach (var run in running)
                try { await Step(run); changed = true; }
                catch (Exception e) { log.LogWarning(e, "run {Run} couldn't take its next step", Stream(run.AutomationId, run.N)); }
            if (changed) await rt.ToAll("automations-changed");
        }
        finally { _one.Release(); }
    }

    /// <summary>The run that started a thread, as the thread line and the composer say it (the automation, its run, who answers), or null.</summary>
    public static object? ThreadStartedBy(Microsoft.Data.Sqlite.SqliteConnection c, long threadId) =>
        c.Query<(long Id, string Name, long N, long? ForId, string? ForName, string Answers)>(@"SELECT a.member_id, a.name, r.n, r.for_id, m.display_name, r.answers
            FROM automation_runs r JOIN automations a ON a.member_id=r.automation_id LEFT JOIN members m ON m.id=r.for_id
            WHERE r.thread_id=@threadId AND r.state NOT IN ('grouped','skipped') ORDER BY r.started_at, r.n LIMIT 1", new { threadId })
            .Select(r => new { automationId = r.Id, name = r.Name, n = r.N, forId = r.ForId, forName = r.ForName, answers = r.Answers }).FirstOrDefault();

    // ---- Schedules ----

    /// <summary>The schedules' clock: for each automation that is on and runs on a schedule, Tick when its time has come: ScheduleDue in
    /// automation-{id}, once for its latest due time since it was last due (or turned on). A server that was down when it was due runs it once,
    /// when it starts. True when something came due.</summary>
    public bool Tick()
    {
        var now = Now();
        List<AutomationRow> on;
        using (var c = db.Open()) on = c.Query<AutomationRow>(Automations.Select + " WHERE state='on'").Where(a => a.Parsed.Trigger.IsSchedule).ToList();
        var due = false;
        foreach (var a in on)
        {
            var trigger = a.Parsed.Trigger;
            store.Append(d =>
            {
                var since = d.Query<(long? LastDue, long? OnAt)>("SELECT last_due, on_at FROM automations WHERE member_id=@id AND state='on'", new { id = a.Id }).FirstOrDefault();
                if (since == default) return [];
                if (trigger.LatestDue(Math.Max(since.LastDue ?? 0, since.OnAt ?? now), now) is not { } at) return [];
                due = true;
                return [new NewEvent(Automations.Stream(a.Id), "ScheduleDue", new { automationId = a.Id, due = at, channelId = trigger.ChannelId })];
            });
        }
        return due;
    }

    // ---- Approvals ----

    public sealed record ApprovalAnswered(int Status, string? Refused);

    /// <summary>Answer approval: only who answers for the run may, while it waits. ApprovalGiven or ApprovalDeclined in the run's stream; Run steps
    /// then goes on (or ends the run, saying it was declined).</summary>
    public ApprovalAnswered Answer(long cardId, long by, bool yes)
    {
        string? refused = null; var status = 200;
        store.Append(d =>
        {
            refused = null; status = 200;
            var step = d.Query<(long AutomationId, long N, long K, string State)>("SELECT automation_id, n, k, state FROM automation_run_steps WHERE post_id=@cardId AND kind='approval'", new { cardId }).FirstOrDefault();
            var channel = d.Scalar<long?>("SELECT channel_id FROM posts WHERE id=@cardId", new { cardId });
            if (step.AutomationId == 0 || channel is null || d.Scalar<int>("SELECT COUNT(*) FROM channels ch WHERE ch.id=@ch AND " + Access.SeesChannel, new { ch = channel, m = by }) == 0)
            { (status, refused) = (404, "No such approval."); return []; }
            var run = d.Query<RunRow>("SELECT * FROM automation_runs WHERE automation_id=@a AND n=@n", new { a = step.AutomationId, n = step.N }).Single();
            if (run.ForId != by) { (status, refused) = (403, $"Only {d.Scalar<string>("SELECT display_name FROM members WHERE id=@f", new { f = run.ForId }) ?? "who answers for the run"} can answer this."); return []; }
            if (step.State != "waiting") { (status, refused) = (409, "It was already answered."); return []; }
            return [new NewEvent(Stream(step.AutomationId, step.N), yes ? "ApprovalGiven" : "ApprovalDeclined",
                new { automationId = step.AutomationId, n = step.N, k = step.K, postId = cardId, threadId = run.ThreadId }, by, by)];
        });
        return new(status, refused);
    }

    // ---- Start runs ----

    /// <summary>RunSkipped's reasons.</summary>
    public const string OwnRun = "posted in one of its own runs", HourlyLimit = "the hourly limit";
    public static TimeSpan Kept = TimeSpan.FromDays(90);

    /// <summary>Start run for the oldest item of the to-do: skipped when a run of its own posted it (the loop guard), joined to the open run for
    /// its key (the same key within the window: RunGrouped, and the joined run's agents are told in its thread), skipped over the hourly limit,
    /// else started. False when the to-do is empty.</summary>
    async Task<bool> StartNext()
    {
        var started = false;
        (long PostId, long[] Agents, long? ForId, string Stream)? told = null;
        store.Append(d =>
        {
            started = false; told = null;
            var item = d.Query<(long AutomationId, long? PostId, long Position, long ChannelId, long? AuthorId, string? Key, string? Skip)>(
                "SELECT automation_id, post_id, position, channel_id, author_id, key, skip FROM automation_todo ORDER BY position, automation_id LIMIT 1").FirstOrDefault();
            if (item.AutomationId == 0) return [];
            started = true;
            var a = d.Query<AutomationRow>(Automations.Select + " WHERE member_id=@id", new { id = item.AutomationId }).Single();
            var def = a.Parsed;
            var (forId, answers) = WhoAnswersFor(d, a, def);
            var post = d.Query<(long Id, long? ThreadId, long CreatedAt)>("SELECT id, thread_id, created_at FROM posts WHERE id=@id", new { id = item.PostId }).FirstOrDefault();
            var n = a.Runs + 1;
            var stream = Stream(a.Id, n);
            var common = new { automationId = a.Id, n, version = a.Version, postId = item.PostId, channelId = item.ChannelId, key = item.Key };
            if (item.Skip is { } loop)
                return [new NewEvent(stream, "RunSkipped", new { common.automationId, common.n, common.version, common.postId, common.channelId, common.key, reason = loop }, a.Id, forId, Causation: item.Position)];
            var now = Now();
            if (item.Key is { } key && d.Query<(long N, long ThreadId, long? ForId, string Answers)>(@"SELECT n, thread_id, for_id, answers FROM automation_runs
                    WHERE automation_id=@a AND key=@key AND state IN ('running','finished','failed') AND started_at>=@since ORDER BY started_at DESC LIMIT 1",
                    new { a = a.Id, key, since = now - def.Trigger.WindowMinutes * 60_000L }).FirstOrDefault() is { N: > 0 } open)
            {
                // the same work: the post joins the open run's thread, and its agents are told there (as the automation, for who answers it)
                var batch = new Batch();
                var grouped = batch.Add(new NewEvent(stream, "RunGrouped", new
                {
                    common.automationId, common.n, common.version, common.postId, common.channelId, common.key, joined = open.N, threadId = open.ThreadId, forId = open.ForId, answers = open.Answers,
                }, a.Id, open.ForId, Causation: item.Position));
                var channel = d.Scalar<string>("SELECT name FROM channels WHERE id=@c", new { c = item.ChannelId }) ?? "";
                var author = d.Scalar<string>("SELECT display_name FROM members WHERE id=@a", new { a = item.AuthorId }) ?? "Someone";
                var line = d.NextId("posts");
                var forName = open.ForId is { } f ? d.Scalar<string>("SELECT display_name FROM members WHERE id=@f", new { f }) : null;
                batch.Add(new NewEvent($"thread-{open.ThreadId}", "MessagePosted", new
                {
                    postId = line, channelId = item.ChannelId, threadId = open.ThreadId,
                    body = $"{author} posted again in #{channel} (post {item.PostId}): the same {(def.Trigger.GroupBy == "author" ? "author" : $"commit {key}")} within {def.Trigger.WindowMinutes} minutes, so it was added to this thread. Read it in #{channel}.",
                    mentions = Array.Empty<string>(), run = stream,
                    automation = new { id = a.Id, name = a.Name, n, forId = open.ForId, forName, answers = open.Answers, grouped = new { joined = open.N, postId = item.PostId, key, authorId = item.AuthorId, at = post.CreatedAt, window = def.Trigger.WindowMinutes } },
                }, a.Id, open.ForId, CausedByIndex: grouped));
                var agents = d.Query<long>("SELECT agent_id FROM automation_run_steps WHERE automation_id=@a AND n=@n AND agent_id IS NOT NULL AND state='done'", new { a = a.Id, n = open.N }).Distinct().ToArray();
                told = (line, agents, open.ForId, stream);
                return batch.Events;
            }
            if (d.Scalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@a AND state IN ('running','finished','failed') AND started_at>=@since",
                    new { a = a.Id, since = now - 3_600_000L }) >= def.RunsAnHour)
                return [new NewEvent(stream, "RunSkipped", new { common.automationId, common.n, common.version, common.postId, common.channelId, common.key, reason = HourlyLimit, limit = def.RunsAnHour }, a.Id, forId, Causation: item.Position)];
            if (item.PostId is null)
            {
                // a schedule's run has no post: it opens its thread with one of its own, as the automation, in the schedule's channel
                var batch = new Batch();
                var opening = d.NextId("posts");
                var startedRun = batch.Add(new NewEvent(stream, "RunStarted", new
                {
                    common.automationId, common.n, common.version, postId = (long?)null, common.channelId, common.key, threadId = opening, forId, answers, due = item.Position,
                }, a.Id, forId, Causation: item.Position));
                var forName = forId is { } f ? d.Scalar<string>("SELECT display_name FROM members WHERE id=@f", new { f }) : null;
                var day = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(now), def.Trigger.Zone());
                batch.Add(new NewEvent($"channel-{item.ChannelId}", "MessagePosted", new
                {
                    postId = opening, channelId = item.ChannelId, threadId = (long?)null, body = $"{a.Name} · {day:ddd d MMM}", mentions = Array.Empty<string>(), run = stream,
                    automation = new { id = a.Id, name = a.Name, n, forId, forName, answers, kind = "opening" },
                }, a.Id, forId, CausedByIndex: startedRun));
                return batch.Events;
            }
            return [new NewEvent(stream, "RunStarted", new
            {
                common.automationId, common.n, common.version, common.postId, common.channelId, common.key, threadId = post.ThreadId ?? item.PostId, forId, answers,
            }, a.Id, forId, Causation: item.Position)];
        });
        // the joined run's agents take the line as a reply (their tasks are open: Give work accepts them again without a new task)
        if (told is { } t)
            foreach (var agent in t.Agents)
                await dispatcher.GiveWork(t.PostId, agent, t.ForId ?? 0, new WorkCause(null, t.Stream));
        return started;
    }

    /// <summary>Runs are kept 90 days: older ones leave Run states (their streams stay in the log).</summary>
    public void Forget(long now)
    {
        using var c = db.Open();
        var before = now - (long)Kept.TotalMilliseconds;
        c.Execute("DELETE FROM automation_run_steps WHERE (automation_id, n) IN (SELECT automation_id, n FROM automation_runs WHERE started_at<@before)", new { before });
        c.Execute("DELETE FROM automation_runs WHERE started_at<@before", new { before });
    }

    /// <summary>Who answers for a run: the named person while they're in the project; otherwise (or when it names them) the project's leads,
    /// answered for by the one who made it if they lead the project, else its longest-standing lead.</summary>
    static (long? ForId, string Answers) WhoAnswersFor(IDecisionContext d, AutomationRow a, AutomationDefinition def)
    {
        if (def.WhoAnswers is { Kind: "person", PersonId: { } person }
            && d.Scalar<int>("SELECT COUNT(*) FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@p AND pm.member_id=@person AND m.removed=0", new { p = a.ProjectId, person }) > 0)
            return (person, "person");
        var leads = d.Query<long>(@"SELECT pm.member_id FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@p AND pm.role='lead' AND m.removed=0
                                   ORDER BY pm.rowid", new { p = a.ProjectId });
        return (leads.Contains(a.MadeBy) ? a.MadeBy : leads.FirstOrDefault() is > 0 and var first ? first : null, "leads");
    }

    // ---- Run steps ----

    /// <summary>How long an approval waits for who answers before the run gives up on it (decided 15 December 2026).</summary>
    public static TimeSpan ApprovalWaits = TimeSpan.FromHours(24);

    /// <summary>Run steps for one running run: each step in turn, as its context's command. A Give work step followed by another step waits until
    /// its agent has answered (its turn ended) or the thread is resolved; an approval waits for who answers (or 24 hours); then the next.</summary>
    async Task Step(RunRow run)
    {
        string? def;
        using (var c = db.Open()) def = c.ExecuteScalar<string?>("SELECT definition FROM automation_versions WHERE automation_id=@a AND version=@v", new { a = run.AutomationId, v = run.Version });
        var steps = def is null ? [] : AutomationDefinition.Parse(def).Steps;
        var stream = Stream(run.AutomationId, run.N);
        for (var k = 1; k <= steps.Length; k++)
        {
            (string State, long? PostId)? at;
            using (var c = db.Open()) at = c.Query<(string, long?)>("SELECT state, post_id FROM automation_run_steps WHERE automation_id=@a AND n=@n AND k=@k", new { a = run.AutomationId, n = run.N, k }).Cast<(string, long?)?>().FirstOrDefault();
            var step = steps[k - 1];
            if (at?.State == "failed") return;           // RunFailed was recorded with it
            if (at?.State == "done")
            {
                // a Give work step's agent answers before the next step goes (an approval of its answer, a post of it)
                if (step.Kind == "giveWork" && k < steps.Length && !Answered(run, k, step.AgentId!.Value)) return;
                continue;
            }
            switch (step.Kind)
            {
                case "giveWork":
                {
                    var (posted, sentAt) = at?.PostId is { } p ? (p, (long?)null) : PostInstruction(run, k, step);
                    if (posted == 0) { Fail(run, k, "the trigger post was deleted"); return; }
                    var given = await dispatcher.GiveWork(posted, step.AgentId!.Value, run.ForId ?? 0, new WorkCause(sentAt ?? SentAt(stream, k), stream));
                    if (given.Refused is { } why) { Fail(run, k, why.ToString().ToLowerInvariant()); return; }
                    store.Append([new NewEvent(stream, "StepDone", new { automationId = run.AutomationId, n = run.N, k, agentId = step.AgentId, threadId = run.ThreadId }, run.AutomationId, run.ForId)]);
                    if (k < steps.Length) return;                    // its agent answers first
                    break;
                }
                case "approval":
                    if (at is null) { AskForApproval(run, k, step, steps.Length); return; }
                    if (!Approval(run, k, at.Value.PostId)) return;      // still waiting, or the run ended with it
                    break;
                case "post":
                    if (Post(run, k, step, steps) is { } failed) { Fail(run, k, failed); return; }
                    break;
            }
        }
        store.Append([new NewEvent(stream, "RunFinished", new { automationId = run.AutomationId, n = run.N }, run.AutomationId, run.ForId)]);
    }

    /// <summary>Whether a Give work step's agent has answered in the run's thread since the step was sent: its turn ended, or the thread was
    /// resolved.</summary>
    bool Answered(RunRow run, int k, long agentId)
    {
        using var c = db.Open();
        var since = SentAt(Stream(run.AutomationId, run.N), k) ?? 0;
        return c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM events WHERE stream_id=@s AND position>@since
            AND (type='ThreadResolved' OR (type IN ('TurnEnded','TurnFailed') AND json_extract(data,'$.agentId')=@agentId AND (type='TurnEnded' OR json_extract(data,'$.ended')=1)))",
            new { s = $"thread-{run.ThreadId}", since, agentId }) > 0;
    }

    /// <summary>Ask for approval: StepSent and ApprovalAsked, whose card (a post in the run's thread) asks who answers for the run, and only them.</summary>
    void AskForApproval(RunRow run, int k, Step step, int of)
    {
        var stream = Stream(run.AutomationId, run.N);
        store.Append(d =>
        {
            var a = d.Query<AutomationRow>(Automations.Select + " WHERE member_id=@id", new { id = run.AutomationId }).Single();
            var channelId = d.Scalar<long>("SELECT channel_id FROM posts WHERE id=@t", new { t = run.ThreadId });
            var forName = run.ForId is { } f ? d.Scalar<string>("SELECT display_name FROM members WHERE id=@f", new { f }) : null;
            var card = d.NextId("posts");
            var batch = new Batch();
            var sent = batch.Add(new NewEvent(stream, "StepSent", new { automationId = run.AutomationId, n = run.N, k, kind = "approval", postId = card }, run.AutomationId, run.ForId));
            batch.Add(new NewEvent(stream, "ApprovalAsked", new
            {
                automationId = run.AutomationId, n = run.N, k, steps = of, postId = card, channelId, threadId = run.ThreadId, name = a.Name, question = step.Question,
                yes = step.Yes, no = step.No, forId = run.ForId, forName, expiresAt = Now() + (long)ApprovalWaits.TotalMilliseconds,
            }, run.AutomationId, run.ForId, CausedByIndex: sent));
            return batch.Events;
        });
    }

    /// <summary>Where an approval stands: answered yes (the step is done: true), answered no or unanswered for 24 hours (the run ends there, saying
    /// so), or still waiting (false).</summary>
    bool Approval(RunRow run, int k, long? card)
    {
        var stream = Stream(run.AutomationId, run.N);
        StoredEvent? answer = store.ReadStream(stream).LastOrDefault(e => e.Type is "ApprovalGiven" or "ApprovalDeclined" or "ApprovalExpired" && e.LongOrNull("k") == k);
        if (answer is null)
        {
            var asked = store.ReadStream(stream).LastOrDefault(e => e.Type == "ApprovalAsked" && e.LongOrNull("k") == k);
            if (asked is null || Now() < (asked.LongOrNull("expiresAt") ?? long.MaxValue)) return false;
            store.Append(d => store.ReadStream(stream).Any(e => e.Type is "ApprovalGiven" or "ApprovalDeclined" or "ApprovalExpired" && e.LongOrNull("k") == k) ? []
                : [new NewEvent(stream, "ApprovalExpired", new { automationId = run.AutomationId, n = run.N, k, postId = card, threadId = run.ThreadId }, run.AutomationId, run.ForId)]);
            answer = store.ReadStream(stream).Last(e => e.Type is "ApprovalGiven" or "ApprovalDeclined" or "ApprovalExpired" && e.LongOrNull("k") == k);
        }
        if (answer.Type == "ApprovalGiven")
        {
            store.Append([new NewEvent(stream, "StepDone", new { automationId = run.AutomationId, n = run.N, k, outcome = "given", by = answer.ActorId }, run.AutomationId, run.ForId)]);
            return true;
        }
        var outcome = answer.Type == "ApprovalDeclined" ? "declined" : "expired";
        store.Append([
            new NewEvent(stream, "StepDone", new { automationId = run.AutomationId, n = run.N, k, outcome, by = answer.ActorId }, run.AutomationId, run.ForId),
            new NewEvent(stream, "RunFinished", new { automationId = run.AutomationId, n = run.N, reason = outcome == "declined" ? "declined at the approval" : "no answer to the approval in 24 hours" }, run.AutomationId, run.ForId),
        ]);
        return false;
    }

    /// <summary>Post: fixed text as the automation, or the last answer (the last message of its last turn) of a Give work step's agent as that agent, "via" the automation (only that
    /// agent, only its answer in this run's thread). Conversation's MessagePosted, caused by the run, so it starts no agent and no automation.
    /// Returns why it couldn't, or null.</summary>
    string? Post(RunRow run, int k, Step step, Step[] steps)
    {
        var stream = Stream(run.AutomationId, run.N);
        string? why = null;
        store.Append(d =>
        {
            why = null;
            var a = d.Query<AutomationRow>(Automations.Select + " WHERE member_id=@id", new { id = run.AutomationId }).Single();
            var channel = d.Query<ChannelRow>("SELECT * FROM channels WHERE id=@id", new { id = step.ChannelId }).FirstOrDefault();
            if (channel is null) { why = "the channel was deleted"; return []; }
            long author = a.Id; string body; object? via = null;
            if (step.AnswerOf is { } of)
            {
                var agent = steps[of - 1].AgentId!.Value;
                var turn = d.Scalar<string?>(@"SELECT correlation FROM events WHERE stream_id=@s AND type='TurnEnded' AND json_extract(data,'$.agentId')=@agent ORDER BY position DESC LIMIT 1",
                    new { s = $"thread-{run.ThreadId}", agent });
                // its answer: the last message of its last turn (what it said before and between tool calls is how it got there)
                body = turn is null ? "" : d.Scalar<string?>(@"SELECT p.body FROM posts p WHERE p.thread_id=@t AND p.author_id=@agent AND p.kind='text' AND p.deleted=0
                    AND p.id IN (SELECT json_extract(data,'$.postId') FROM events WHERE stream_id=@s AND type='AgentReplied' AND correlation=@turn) ORDER BY p.id DESC LIMIT 1",
                    new { t = run.ThreadId, agent, s = $"thread-{run.ThreadId}", turn }) ?? "";
                if (body.Trim().Length == 0) { why = "the agent had no answer to post"; return []; }
                author = agent;
                via = new { automationId = a.Id, name = a.Name, n = run.N };
            }
            else body = Expand(step.Text ?? "", channel.Name, a.Name);
            var postId = d.NextId("posts");
            var batch = new Batch();
            var sent = batch.Add(new NewEvent(stream, "StepSent", new { automationId = run.AutomationId, n = run.N, k, kind = "post", postId, channelId = channel.Id, agentId = via is null ? (long?)null : author }, run.AutomationId, run.ForId));
            batch.Add(new NewEvent($"channel-{channel.Id}", "MessagePosted", via is null
                ? new { postId, channelId = channel.Id, threadId = (long?)null, body, mentions = Array.Empty<string>(), run = stream, via = (object?)null,
                        automation = (object?)new { id = a.Id, name = a.Name, n = run.N, forId = run.ForId, answers = run.Answers, kind = "post" } }
                : new { postId, channelId = channel.Id, threadId = (long?)null, body, mentions = Array.Empty<string>(), run = stream, via = (object?)via, automation = (object?)null },
                author, run.ForId, CausedByIndex: sent));
            batch.Add(new NewEvent(stream, "StepDone", new { automationId = run.AutomationId, n = run.N, k, posted = postId }, run.AutomationId, run.ForId));
            return batch.Events;
        });
        return why;
    }

    long? SentAt(string stream, int k)
    {
        using var c = db.Open();
        return c.ExecuteScalar<long?>("SELECT position FROM events WHERE stream_id=@stream AND type='StepSent' AND json_extract(data,'$.k')=@k", new { stream, k });
    }

    void Fail(RunRow run, int k, string reason)
    {
        var stream = Stream(run.AutomationId, run.N);
        store.Append([
            new NewEvent(stream, "StepFailed", new { automationId = run.AutomationId, n = run.N, k, reason }, run.AutomationId, run.ForId),
            new NewEvent(stream, "RunFailed", new { automationId = run.AutomationId, n = run.N, k, reason }, run.AutomationId, run.ForId),
        ]);
    }

    /// <summary>Give work's first half: StepSent, and the step's instruction posted in the trigger post's thread as the automation (the thread
    /// opened for who answers, so a team agent's asks go to them). Returns the instruction's post id (0 when the trigger post is gone) and
    /// StepSent's position.</summary>
    (long PostId, long? SentAt) PostInstruction(RunRow run, int k, Step step)
    {
        long postId = 0;
        var stored = store.Append(d =>
        {
            postId = 0;
            var root = run.ThreadId ?? run.PostId ?? 0;
            var trigger = d.Query<PostRow>("SELECT * FROM posts WHERE id=@root AND deleted=0", new { root }).FirstOrDefault();
            if (trigger is null) return [];
            var a = d.Query<AutomationRow>(Automations.Select + " WHERE member_id=@id", new { id = run.AutomationId }).Single();
            var channel = d.Query<ChannelRow>("SELECT * FROM channels WHERE id=@id", new { id = trigger.ChannelId }).Single();
            var authorName = d.Scalar<string>("SELECT display_name FROM members WHERE id=@a", new { a = trigger.AuthorId }) ?? "";
            var forName = run.ForId is { } f ? d.Scalar<string>("SELECT display_name FROM members WHERE id=@f", new { f }) : null;
            var stream = Stream(run.AutomationId, run.N);
            var batch = new Batch();
            postId = d.NextId("posts");
            var sent = batch.Add(new NewEvent(stream, "StepSent", new { automationId = run.AutomationId, n = run.N, k, kind = step.Kind, agentId = step.AgentId, postId },
                run.AutomationId, run.ForId));
            ThreadCommands.OpenThread(d, batch, root, channel.Id, run.ForId, causedByIndex: sent);
            var body = Expand(step.Instruction ?? "", channel.Name, authorName);
            batch.Add(new NewEvent($"thread-{root}", "MessagePosted", new
            {
                postId, channelId = channel.Id, threadId = root, body, mentions = Array.Empty<string>(),
                run = stream,                   // caused by a run: it never triggers an automation (the loop guard), nor counts as a person speaking
                automation = new { id = a.Id, name = a.Name, n = run.N, forId = run.ForId, forName, answers = run.Answers, agentId = step.AgentId, about = root },
            }, a.Id, run.ForId, CausedByIndex: sent));
            return batch.Events;
        });
        return (postId, stored.FirstOrDefault(e => e.Type == "StepSent")?.Position);
    }

    /// <summary>An automation's instruction as its agent gets it (AGENTS.md rule 4: say who's speaking): from the automation, for whoever answers
    /// for the run, about the post the thread hangs off, which the agent reads itself.</summary>
    public static string Prompt(string automation, long n, string? forHandle, string channel, long thread, string text)
    {
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");
        return $"<cowork-message from=\"automation\" name=\"{Esc(automation)}\" run=\"{n}\"" + (forHandle is null ? "" : $" for=\"@{Esc(forHandle)}\"") +
            $" channel=\"#{Esc(channel)}\" thread=\"{thread}\" about=\"an automation in this project gave you this work; the post this thread hangs off is what it is about: " +
            $"read it with cowork_read_channel({{ threadId: {thread} }}). Asks go to whoever answers for the run\">" +
            $"{text.Replace("</cowork-message", "&lt;/cowork-message")}</cowork-message>";
    }

    static readonly Regex Variable = new(@"\{\s*(post\.link|post\.author|post\.channel)\s*\}", RegexOptions.Compiled);

    /// <summary>The instruction with its variables: <c>{post.link}</c> names the post the thread hangs off (never its text), <c>{post.author}</c>
    /// who wrote it, <c>{post.channel}</c> where.</summary>
    public static string Expand(string instruction, string channel, string author) => Variable.Replace(instruction, m => m.Groups[1].Value switch
    {
        "post.link" => "the post this thread hangs off",
        "post.author" => author,
        _ => "#" + channel,
    });
}

/// <summary>Runs Automations' automations: woken when a post is committed (so an agent is visibly working within a second) and every few seconds
/// besides, so a restart or a missed wake loses nothing.</summary>
public sealed class AutomationWork(AutomationRuns runs, IEventStore store, ILogger<AutomationWork> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(5);
    static readonly HashSet<string> Wakers = ["MessagePosted", "AutomationTurnedOn", "RunStarted", "TurnEnded", "TurnFailed", "ThreadResolved", "ApprovalGiven", "ApprovalDeclined"];
    readonly SemaphoreSlim _wake = new(0);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => Wakers.Contains(e.Type))) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        var forgotAt = 0L;
        while (!ct.IsCancellationRequested)
        {
            if (runs.Now() - forgotAt > 3_600_000L) try { runs.Forget(runs.Now()); forgotAt = runs.Now(); } catch (Exception e) { log.LogWarning(e, "old runs couldn't be forgotten"); }
            try { await runs.Work(); }
            catch (Exception e) { log.LogWarning(e, "automations couldn't run"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }
}
