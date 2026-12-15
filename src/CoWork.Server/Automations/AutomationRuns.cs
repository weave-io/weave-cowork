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
            var changed = false;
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
            var item = d.Query<(long AutomationId, long PostId, long Position, long ChannelId, long? AuthorId, string? Key, string? Skip)>(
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
            if (at?.State == "done") continue;
            if (at?.State == "failed") return;           // RunFailed was recorded with it
            var step = steps[k - 1];
            var (posted, sentAt) = at?.PostId is { } p ? (p, (long?)null) : PostInstruction(run, k, step);
            if (posted == 0) { Fail(run, k, "the trigger post was deleted"); return; }
            var given = await dispatcher.GiveWork(posted, step.AgentId!.Value, run.ForId ?? 0, new WorkCause(sentAt ?? SentAt(stream, k), stream));
            if (given.Refused is { } why) { Fail(run, k, why.ToString().ToLowerInvariant()); return; }
            store.Append([new NewEvent(stream, "StepDone", new { automationId = run.AutomationId, n = run.N, k, agentId = step.AgentId, threadId = run.ThreadId }, run.AutomationId, run.ForId)]);
        }
        store.Append([new NewEvent(stream, "RunFinished", new { automationId = run.AutomationId, n = run.N }, run.AutomationId, run.ForId)]);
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
    static readonly HashSet<string> Wakers = ["MessagePosted", "AutomationTurnedOn", "RunStarted"];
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
