using System.Security.Claims;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Automations' routes: a project's automations, which everyone in the project reads and only its leads change (Save, Turn on, Turn off), and
/// the bootstrap's automations (the authors of what they post, the channels they watch, the agents they give work to).
/// </summary>
public static class AutomationsApi
{
    static IResult Err(int status, string message) => Results.Json(new { error = message }, statusCode: status);
    static long Me(HttpContext ctx) => long.Parse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    const long Week = 7L * 24 * 60 * 60 * 1000;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/api/projects/{projectId:long}/automations").RequireAuthorization();
        g.MapGet("", (long projectId, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me)) return Err(404, "No such project.");
            return Results.Ok(new
            {
                canManage = Access.IsLead(c, projectId, me),
                leads = Leads(c, projectId),
                automations = Automations.InProject(c, projectId).Select(a => View(c, a)).ToList(),
            });
        });
        g.MapGet("/{id:long}", (long projectId, long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me) || Automations.Find(c, id) is not { } a || a.ProjectId != projectId) return Err(404, "No such automation.");
            return Results.Ok(new { canManage = Access.IsLead(c, projectId, me), leads = Leads(c, projectId), automation = View(c, a), runs = Runs(c, a, 5) });
        });
        // its runs, the last 90 days', newest first; and one run's steps and its stream's events (Runs and the run page)
        g.MapGet("/{id:long}/runs", (long projectId, long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me) || Automations.Find(c, id) is not { } a || a.ProjectId != projectId) return Err(404, "No such automation.");
            return Results.Ok(new { automation = new { id = a.Id, name = a.Name, state = a.State }, canManage = Access.IsLead(c, projectId, me), runs = Runs(c, a, 500) });
        });
        g.MapGet("/{id:long}/runs/{n:long}", (long projectId, long id, long n, HttpContext ctx, Db db, IEventStore store) =>
        {
            using var c = db.Open();
            var me = Me(ctx);
            if (!Access.CanSeeProject(c, projectId, me) || Automations.Find(c, id) is not { } a || a.ProjectId != projectId) return Err(404, "No such automation.");
            var run = c.QueryFirstOrDefault<RunRow>("SELECT * FROM automation_runs WHERE automation_id=@id AND n=@n", new { id, n });
            if (run is null) return Err(404, "No such run (runs are kept 90 days).");
            return Results.Ok(new { automation = new { id = a.Id, name = a.Name, state = a.State }, canManage = Access.IsLead(c, projectId, me), run = RunView(c, run), events = RunEvents(c, store, run) });
        });
        // Receive webhook: an outside system posts a signed message (no sign-in: the signature is the proof)
        app.MapPost(Hooks.Route, async (string hookId, HttpContext ctx, Hooks hooks) =>
        {
            if (ctx.Request.ContentLength > Hooks.MaxBody) return Err(413, "That's too big (256 KB at most).");
            using var reader = new StreamReader(ctx.Request.Body);
            var body = await reader.ReadToEndAsync();
            if (body.Length > Hooks.MaxBody) return Err(413, "That's too big (256 KB at most).");
            var h = ctx.Request.Headers;
            var done = hooks.Receive(hookId, h["webhook-id"].FirstOrDefault(), h["webhook-timestamp"].FirstOrDefault(), h["webhook-signature"].FirstOrDefault(), body);
            return done.Status == 200 ? Results.Ok(new { ok = true, message = done.Message }) : Err(done.Status, done.Message);
        }).AllowAnonymous();
        // a webhook's deliveries (the latest 50) and the fields of the latest one's payload, for the builder; a new signing secret (leads)
        g.MapGet("/{id:long}/deliveries", (long projectId, long id, HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            if (!Access.CanSeeProject(c, projectId, Me(ctx)) || Automations.Find(c, id) is not { } a || a.ProjectId != projectId) return Err(404, "No such automation.");
            var rows = c.Query<(long Position, string? WebhookId, long At, string State, bool Matched, string? Reason, string? Payload)>(
                "SELECT position, webhook_id, at, state, matched, reason, payload FROM automation_deliveries WHERE automation_id=@id ORDER BY position DESC LIMIT 50", new { id }).ToList();
            var sample = rows.FirstOrDefault(r => r.Payload is not null).Payload is { } p ? Payload.Fields(JsonDocument.Parse(p).RootElement).Select(f => new { path = f.Path, value = f.Value.Length > 120 ? f.Value[..120] + "…" : f.Value }).ToList() : null;
            var hookId = c.ExecuteScalar<string?>("SELECT hook_id FROM automations WHERE member_id=@id", new { id });
            return Results.Ok(new
            {
                address = hookId is null ? null : $"{ctx.Request.Scheme}://{ctx.Request.Host}/hooks/{hookId}",
                deliveries = rows.Select(r => new { at = r.At, webhookId = r.WebhookId, state = r.State, matched = r.Matched, reason = r.Reason,
                    key = r.Payload is null ? null : a.Parsed.Trigger.KeyOf(JsonDocument.Parse(r.Payload).RootElement) }),
                sample,
            });
        });
        g.MapPost("/{id:long}/secret", (long projectId, long id, HttpContext ctx, Automations automations, Realtime rt) =>
        {
            var done = automations.NewSecret(projectId, id, Me(ctx));
            return done.Refused is not null ? Err(done.Status, done.Refused) : Results.Ok(new { id = done.Id, secrets = done.Secrets });
        });
        // Try again: a failed step of a run, sent once more (leads)
        g.MapPost("/{id:long}/runs/{n:long}/steps/{k:long}/again", (long projectId, long id, long n, long k, HttpContext ctx, AutomationRuns runs) =>
        {
            var done = runs.TryAgain(projectId, id, n, k, Me(ctx));
            return done.Refused is not null ? Err(done.Status, done.Refused) : Results.Ok(new { ok = true });
        });
        // the hosts outgoing webhooks may call: everyone reads, admins set
        app.MapGet("/api/automations/allowed-hosts", (HttpContext ctx, Db db) =>
        {
            using var c = db.Open();
            return Results.Ok(new { hosts = Automations.AllowedHosts(c), canManage = Access.IsAdmin(c, Me(ctx)) });
        }).RequireAuthorization();
        app.MapPut("/api/automations/allowed-hosts", (AllowedHostsBody b, HttpContext ctx, Automations automations) =>
        {
            var done = automations.SetAllowedHosts(b.Hosts, Me(ctx));
            return done.Refused is not null ? Err(done.Status, done.Refused) : Results.Ok(new { ok = true });
        }).RequireAuthorization();
        // Fill in form: the answers post as the person
        app.MapPost("/api/automations/{id:long}/form", (long id, FormAnswers b, HttpContext ctx, Forms forms) =>
        {
            var done = forms.Fill(id, b.Answers, Me(ctx));
            return done.Refused is not null ? Err(done.Status, done.Refused) : Results.Ok(new { postId = done.PostId });
        }).RequireAuthorization();
        // Try it on past events: the to-do built over the last 14 days of stored events for an automation that may not be saved; sends nothing
        g.MapPost("/replay", (long projectId, AutomationBody b, long? id, HttpContext ctx, AutomationReplay replay) =>
        {
            var done = replay.Replay(projectId, b, id, Me(ctx));
            return done.Refused is not null ? Err(done.Status, done.Refused) : Results.Ok(done.Result);
        });
        // Answer approval: who answers for the run says yes or no on the card
        app.MapPost("/api/approvals/{postId:long}/answer", (long postId, ApprovalAnswer b, HttpContext ctx, AutomationRuns runs) =>
        {
            if (b.Answer is not ("yes" or "no")) return Err(400, "Answer yes or no.");
            var done = runs.Answer(postId, Me(ctx), b.Answer == "yes");
            return done.Refused is null ? Results.Ok(new { ok = true }) : Err(done.Status, done.Refused);
        }).RequireAuthorization();
        g.MapPost("", (long projectId, AutomationBody b, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.Save(projectId, null, b, me)));
        g.MapPut("/{id:long}", (long projectId, long id, AutomationBody b, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.Save(projectId, id, b, me)));
        g.MapPost("/{id:long}/on", (long projectId, long id, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.TurnOn(projectId, id, me)));
        g.MapPost("/{id:long}/off", (long projectId, long id, HttpContext ctx, Automations automations, Realtime rt) => Command(ctx, rt, me => automations.TurnOff(projectId, id, me)));
    }

    static async Task<IResult> Command(HttpContext ctx, Realtime rt, Func<long, Automations.Outcome> command)
    {
        var done = command(Me(ctx));
        if (done.Refused is not null) return Err(done.Status, done.Refused);
        await rt.ToAll("bootstrap-changed");             // its name as an author, the channel it watches and the project's list change for everyone
        return Results.Ok(new { id = done.Id, secrets = done.Secrets });          // a signing secret this save made: shown once
    }

    static List<string> Leads(SqliteConnection c, long projectId) =>
        c.Query<string>("SELECT m.display_name FROM project_members pm JOIN members m ON m.id=pm.member_id WHERE pm.project_id=@projectId AND pm.role='lead' AND m.removed=0 ORDER BY pm.rowid", new { projectId }).ToList();

    static string? Name(SqliteConnection c, long? id) => id is { } m ? c.ExecuteScalar<string?>("SELECT display_name FROM members WHERE id=@m", new { m }) : null;
    static string? Handle(SqliteConnection c, long? id) => id is { } m ? c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@m", new { m }) : null;

    /// <summary>An automation as its project's list and the builder show it: what it watches and does (with the names a sentence needs), who
    /// answers, who made it, and its runs this week.</summary>
    static object View(SqliteConnection c, AutomationRow a)
    {
        var def = a.Parsed;
        var since = Db.Now() - Week;
        return new
        {
            id = a.Id, name = a.Name, state = a.State, version = a.Version,
            trigger = new
            {
                kind = def.Trigger.Kind, channelId = def.Trigger.ChannelId, channel = Q.Channel(c, def.Trigger.ChannelId)?.Name,
                author = new { kind = def.Trigger.Author, id = def.Trigger.AuthorId, name = Name(c, def.Trigger.AuthorId) },
                contains = def.Trigger.Contains, notAReply = def.Trigger.NotAReply, groupBy = def.Trigger.GroupBy, windowMinutes = def.Trigger.WindowMinutes,
                days = def.Trigger.Days, at = def.Trigger.At, timeZone = def.Trigger.TimeZone, where = def.Trigger.Where, groupField = def.Trigger.GroupField, form = def.Trigger.Form,
                emoji = def.Trigger.Emoji, waitMinutes = def.Trigger.WaitMinutes, resolvedBy = def.Trigger.ResolvedBy, resolvedByHandle = Handle(c, def.Trigger.ResolvedBy),
            },
            runsAnHour = def.RunsAnHour,
            steps = def.Steps.Select(s => new
            {
                kind = s.Kind, agentId = s.AgentId, agent = s.AgentId is null ? null : c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@a", new { a = s.AgentId }), instruction = s.Instruction,
                question = s.Question, yes = s.Yes, no = s.No, channelId = s.ChannelId, channel = s.ChannelId is { } ch ? Q.Channel(c, ch)?.Name : null, text = s.Text, answerOf = s.AnswerOf,
                url = s.Url, whenResolved = s.WhenResolved,
            }),
            whoAnswers = new { kind = def.WhoAnswers.Kind, personId = def.WhoAnswers.PersonId, name = Name(c, def.WhoAnswers.PersonId) },
            madeBy = a.MadeBy, madeByName = Name(c, a.MadeBy), savedAt = a.SavedAt,
            pausedWhy = a.PausedWhy, pausedAt = a.PausedAt,
            draftedBy = a.DraftedBy is { } ag ? c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@ag", new { ag }) : null, draftedIn = a.DraftedIn,
            nextDue = a.Parsed.Trigger.IsSchedule ? a.Parsed.Trigger.NextDue(Db.Now()) : null,
            runsThisWeek = c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND started_at>=@since AND state NOT IN ('grouped','skipped')", new { id = a.Id, since }),
            lastRunAt = c.ExecuteScalar<long?>("SELECT MAX(started_at) FROM automation_runs WHERE automation_id=@id", new { id = a.Id }),
            failedRuns = c.ExecuteScalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND state='failed' AND started_at>=@since", new { id = a.Id, since }),
        };
    }

    /// <summary>Its latest runs (the last 90 days'), newest first: what started each, where it works, who answers, how it stands.</summary>
    static List<object> Runs(SqliteConnection c, AutomationRow a, int limit = 50) =>
        c.Query<RunRow>("SELECT * FROM automation_runs WHERE automation_id=@id AND started_at>=@since ORDER BY n DESC LIMIT @limit",
            new { id = a.Id, since = Db.Now() - (long)AutomationRuns.Kept.TotalMilliseconds, limit }).Select(r => RunView(c, r)).ToList();

    /// <summary>A run as the Runs screen and the run page show it: the post that started it (whose, where, its first words), each step, how it
    /// ended and why.</summary>
    static object RunView(SqliteConnection c, RunRow r)
    {
        var post = r.PostId is { } p ? c.QueryFirstOrDefault<PostRow>("SELECT * FROM posts WHERE id=@p AND deleted=0", new { p }) : null;
        // what started it: a post, its schedule's time or a delivery to its webhook (the event its first event says it was caused by)
        var cause = r.PostId is not null ? "post" : c.ExecuteScalar<string?>("SELECT c.type FROM events s JOIN events c ON c.position=s.causation WHERE s.stream_id=@stream AND s.version=1",
            new { stream = AutomationRuns.Stream(r.AutomationId, r.N) }) switch { "ScheduleDue" => "schedule", "WebhookReceived" => "webhook", _ => "post" };
        return new
        {
            cause,
            n = r.N, version = r.Version, state = r.State, postId = r.PostId, threadId = r.ThreadId, forId = r.ForId, forName = Name(c, r.ForId), answers = r.Answers,
            startedAt = r.StartedAt, endedAt = r.EndedAt, why = r.Why, key = r.Key, joined = r.Joined,
            trigger = post is null ? null : new
            {
                authorId = post.AuthorId, author = Name(c, post.AuthorId), channelId = post.ChannelId, channel = Q.Channel(c, post.ChannelId)?.Name,
                excerpt = post.Body.Length > 160 ? post.Body[..160] + "…" : post.Body, threadTitle = r.ThreadId is { } t ? ThreadList.TitleFor(c, t) : null,
            },
            steps = c.Query<(long K, string Kind, string State, long? AgentId, string? Why, long At)>(
                    "SELECT k, kind, state, agent_id, why, at FROM automation_run_steps WHERE automation_id=@a AND n=@n ORDER BY k", new { a = r.AutomationId, n = r.N })
                .Select(s => new { k = s.K, kind = s.Kind, state = s.State, agentId = s.AgentId, agent = s.AgentId is { } ag ? c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@ag", new { ag }) : null, why = s.Why, at = s.At }).ToList(),
        };
    }

    /// <summary>The run's stream as the run page lists it, each as a command (what a step sent) or an event, with what it says: RunStarted "by
    /// MessagePosted in channel-3", Give work "to fixer, for Rosa", StepDone "TaskAccepted in task-12-4" …</summary>
    static List<object> RunEvents(SqliteConnection c, IEventStore store, RunRow run)
    {
        var stream = AutomationRuns.Stream(run.AutomationId, run.N);
        var list = new List<object>();
        foreach (var e in store.ReadStream(stream))
        {
            string kind = "event", name = e.Type, detail = "";
            switch (e.Type)
            {
                case "RunStarted" or "RunGrouped" or "RunSkipped":
                    var cause = e.Causation is { } pos ? c.QueryFirstOrDefault<(string Type, string StreamId)>("SELECT type, stream_id FROM events WHERE position=@pos", new { pos }) : default;
                    detail = string.Join(" · ", new[]
                    {
                        cause.Type is null ? null : $"by {cause.Type} in {cause.StreamId}",
                        e.Type == "RunGrouped" ? $"joined run {e.LongOrNull("joined")}" : null,
                        e.Type == "RunSkipped" ? e.Str("reason") : null,
                        e.Str("key") is { } key ? $"key {key}" : null,
                    }.Where(x => x is not null));
                    break;
                case "StepSent" when e.Str("kind") == "approval":
                    kind = "command"; name = "Ask for approval"; detail = $"of {Name(c, run.ForId) ?? "who answers"}";
                    break;
                case "StepSent" when e.Str("kind") == "webhook":
                    kind = "command"; name = "Send webhook"; detail = $"{e.Str("url")} · webhook-id {e.Str("webhookId")}";
                    break;
                case "WebhookSent" or "WebhookFailed":
                    detail = $"try {e.LongOrNull("number") ?? e.LongOrNull("try")} · {(e.LongOrNull("status") is { } st ? st.ToString() : e.Str("error"))}";
                    break;
                case "StepRetried":
                    kind = "command"; name = "Try again"; detail = $"by {Name(c, e.ActorId)} · step {e.LongOrNull("k")}";
                    break;
                case "StepSent" when e.Str("kind") == "post":
                    kind = "command"; name = "Post";
                    detail = $"in #{Q.Channel(c, e.LongOrNull("channelId") ?? 0)?.Name}{(e.LongOrNull("agentId") is { } by ? $", as {c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@by", new { by })} via the automation" : ", as the automation")}";
                    break;
                case "StepSent":
                    kind = "command"; name = "Give work";
                    detail = $"to {(e.LongOrNull("agentId") is { } ag ? c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@ag", new { ag }) : "an agent")}{(Name(c, run.ForId) is { } f ? $", for {f}" : "")}";
                    break;
                case "ApprovalGiven" or "ApprovalDeclined": detail = $"by {Name(c, e.ActorId)}"; break;
                case "ApprovalExpired": detail = "no answer in 24 hours"; break;
                case "RunFinished" when e.Str("reason") is { } reason: detail = reason; break;
                case "StepDone" when e.Str("outcome") is { } outcome:
                    detail = $"step {e.LongOrNull("k")} · {(outcome == "given" ? "approved" : outcome)}";
                    break;
                case "StepDone" when e.LongOrNull("posted") is { } posted:
                    detail = $"step {e.LongOrNull("k")} · MessagePosted, post {posted}";
                    break;
                case "StepDone":
                    var accepted = c.QueryFirstOrDefault<string?>("SELECT stream_id FROM events WHERE type='TaskAccepted' AND json_extract(data,'$.run')=@stream AND json_extract(data,'$.agentId')=@agent ORDER BY position LIMIT 1",
                        new { stream, agent = e.LongOrNull("agentId") });
                    detail = accepted is null ? $"step {e.LongOrNull("k")}" : $"step {e.LongOrNull("k")} · TaskAccepted in {accepted}";
                    break;
                case "StepFailed": detail = $"step {e.LongOrNull("k")} · {e.Str("reason")}"; break;
                case "RunFailed": detail = $"step {e.LongOrNull("k")}"; break;
            }
            list.Add(new { at = e.OccurredAt, kind, name, detail, position = e.Position, k = e.LongOrNull("k") });
        }
        return list;
    }

    /// <summary>The runs that failed in the last 7 days that <paramref name="me"/> is told about, newest first: those they answered for, and every
    /// one in a project they lead. One line each in their Activity.</summary>
    public static List<object> FailedRunsFor(SqliteConnection c, long me, long now) =>
        c.Query<(long AutomationId, long N, long ProjectId, string Name, string? Why, long StartedAt, long? EndedAt, long? ForId)>(@"SELECT r.automation_id, r.n, a.project_id, a.name, r.why, r.started_at, r.ended_at, r.for_id
            FROM automation_runs r JOIN automations a ON a.member_id=r.automation_id
            WHERE r.state='failed' AND r.started_at>=@since
              AND (r.for_id=@me OR EXISTS (SELECT 1 FROM project_members pm WHERE pm.project_id=a.project_id AND pm.member_id=@me AND pm.role='lead'))
            ORDER BY r.started_at DESC LIMIT 20", new { me, since = now - Week })
            .Select(r => (object)new
            {
                automationId = r.AutomationId, n = r.N, projectId = r.ProjectId, name = r.Name, at = r.EndedAt ?? r.StartedAt, forName = Name(c, r.ForId),
                step = c.QueryFirstOrDefault<(long K, long? AgentId)>("SELECT k, agent_id FROM automation_run_steps WHERE automation_id=@a AND n=@n AND state='failed'", new { a = r.AutomationId, n = r.N }) is { K: > 0 } s
                    ? new { k = s.K, agent = s.AgentId is { } ag ? c.ExecuteScalar<string?>("SELECT handle FROM members WHERE id=@ag", new { ag }) : null } : null,
                why = r.Why,
            }).ToList();

    /// <summary>The automations that are paused that <paramref name="me"/> is told about: those they answer for (or, when it names the leads,
    /// that they lead). One line each in their Activity, until it's turned on or off.</summary>
    public static List<object> PausedFor(SqliteConnection c, long me) =>
        c.Query<AutomationRow>(Automations.Select + " WHERE state='paused' ORDER BY paused_at DESC")
            .Where(a => a.Parsed.WhoAnswers is { Kind: "person" or "caused", PersonId: { } p } && p == me && Access.ProjectRole(c, a.ProjectId, me) is not null
                        || (a.Parsed.WhoAnswers.Kind == "leads" || a.Parsed.WhoAnswers.PersonId is { } q && Access.ProjectRole(c, a.ProjectId, q) is null) && Access.IsLead(c, a.ProjectId, me))
            .Select(a => (object)new { automationId = a.Id, projectId = a.ProjectId, name = a.Name, why = a.PausedWhy, at = a.PausedAt }).ToList();

    /// <summary>The approvals waiting for <paramref name="me"/>: cards in channels they see whose run they answer for. In their Activity, and
    /// counted with the asks.</summary>
    public static List<object> ApprovalsFor(SqliteConnection c, long me)
    {
        var visible = Access.VisibleChannelIds(c, me).ToHashSet();
        return c.Query<PostRow>("SELECT * FROM posts WHERE kind='approval' AND deleted=0 AND json_extract(meta,'$.approval.status')='pending' AND json_extract(meta,'$.approval.forId')=@me ORDER BY id DESC LIMIT 50", new { me })
            .Where(p => visible.Contains(p.ChannelId))
            .Select(p => (object)new
            {
                postId = p.Id, threadId = p.ThreadId, channelId = p.ChannelId, channelName = Q.Channel(c, p.ChannelId)?.Name, question = p.Body, at = p.CreatedAt,
                threadTitle = p.ThreadId is { } t ? ThreadList.TitleFor(c, t) : null, approval = JsonSerializer.Deserialize<JsonElement>(p.Meta ?? "{}").GetProperty("approval"),
            }).ToList();
    }

    /// <summary>The bootstrap's automations: those of projects the caller can see (their posts need an author's name; a channel says what
    /// watches it). Never their instructions.</summary>
    public static object Bootstrap(SqliteConnection c, long me) =>
        c.Query<AutomationRow>(Automations.Select + " ORDER BY name COLLATE NOCASE").Where(a => Access.CanSeeProject(c, a.ProjectId, me)).Select(a => new
        {
            id = a.Id, name = a.Name, projectId = a.ProjectId, state = a.State, channelId = a.ChannelId,
            agentIds = a.Parsed.Steps.Where(s => s.AgentId is not null).Select(s => s.AgentId!.Value).Distinct().ToList(),
            form = a.Parsed.Trigger.Form,                       // a form: its questions, for the composer's + in its channel
            kind = a.Parsed.Trigger.Kind, emoji = a.Parsed.Trigger.Emoji,  // what it watches, for the line under a channel's composer
        }).ToList();
}

/// <summary>An answer to an approval's card: "yes" or "no".</summary>
public record ApprovalAnswer(string? Answer);

/// <summary>The hosts outgoing webhooks may call.</summary>
public record AllowedHostsBody(string[]? Hosts);

/// <summary>A form's answers, one per question, in order.</summary>
public record FormAnswers(string?[]? Answers);
