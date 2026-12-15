using Dapper;
using System.Text.Json;

namespace CoWork.Server;

/// <summary>
/// Automations' inline projections: <c>automations</c> and <c>automation_versions</c> from <c>automation-{id}</c> (with the automation's row in
/// <c>members</c>, of kind 'automation', so what it posts has an author); the Automation to-do (<c>automation_todo</c>), each post that matches
/// an automation that is on and that no run has taken yet; and Run states (<c>automation_runs</c>, <c>automation_run_steps</c>) from the run
/// streams. The to-do and the run that takes an item are in the same log, so a rebuild gives the same to-do.
/// </summary>
public sealed class AutomationProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "AutomationSaved":
            case "AutomationDrafted":
            {
                var id = e.Long("automationId");
                var version = (int)e.Long("version");
                var def = Definition(e);
                var channel = def.Trigger.ChannelId;
                if (version == 1)
                {
                    x.Execute("INSERT INTO members(id, kind, handle, display_name, created_at) VALUES (@id,'automation',@h,@name,@at)",
                        new { id, h = Automations.Handle(id), name = e.Str("name"), at = e.OccurredAt });
                    // a draft (an agent's) is made by whoever it answers to, drafted by the agent; it is a draft until a lead turns it on
                    var draft = e.Type == "AutomationDrafted";
                    x.Execute(@"INSERT INTO automations(member_id, project_id, name, version, state, definition, channel_id, made_by, made_at, saved_by, saved_at, drafted_by, drafted_in)
                                VALUES (@id,@p,@name,@version,@state,@def,@channel,@by,@at,@by,@at,@drafter,@thread)",
                        new { id, p = e.Long("projectId"), name = e.Str("name"), version, state = draft ? "draft" : "off", def = def.ToJson(), channel, by = (draft ? e.OnBehalfOf : e.ActorId) ?? 0, at = e.OccurredAt,
                              drafter = draft ? e.ActorId : null, thread = e.LongOrNull("threadId") });
                }
                else
                {
                    x.Execute("UPDATE members SET display_name=@name WHERE id=@id", new { id, name = e.Str("name") });
                    x.Execute("UPDATE automations SET name=@name, version=@version, definition=@def, channel_id=@channel, saved_by=@by, saved_at=@at WHERE member_id=@id",
                        new { id, name = e.Str("name"), version, def = def.ToJson(), channel, by = e.ActorId ?? 0, at = e.OccurredAt });
                }
                if (e.Str("hookId") is { } hook) x.Execute("UPDATE automations SET hook_id=@hook WHERE member_id=@id", new { id, hook });
                x.Execute("INSERT OR REPLACE INTO automation_versions(automation_id, version, definition, saved_by, saved_at) VALUES (@id,@version,@def,@by,@at)",
                    new { id, version, def = def.ToJson(), by = e.ActorId ?? 0, at = e.OccurredAt });
                break;
            }
            case "AutomationTurnedOn":
                x.Execute("UPDATE automations SET state='on', on_at=@at, paused_why=NULL, paused_at=NULL WHERE member_id=@id", new { id = e.Long("automationId"), at = e.OccurredAt });
                if (e.Str("hookId") is { } turnedOnHook) x.Execute("UPDATE automations SET hook_id=@hook WHERE member_id=@id", new { id = e.Long("automationId"), hook = turnedOnHook });   // a drafted webhook's address
                break;
            case "WebhookSecretChanged":
                x.Execute("UPDATE automations SET old_secret_until=@until WHERE member_id=@id", new { id = e.Long("automationId"), until = e.LongOrNull("oldWorksUntil") });
                break;
            case "WebhookHostsChanged":
                x.Execute("INSERT OR REPLACE INTO settings(key, value) VALUES ('webhook_hosts', @hosts)", new { hosts = e.Data.GetProperty("hosts").GetRawText() });
                break;
            // a webhook's delivery: kept with its payload, and an item of the to-do when its conditions hold (and the automation is on)
            case "WebhookReceived":
            {
                var id = e.Long("automationId");
                var matched = e.Bool("matched");
                x.Execute("INSERT OR IGNORE INTO automation_deliveries(position, automation_id, webhook_id, at, state, matched, payload) VALUES (@pos,@id,@wid,@at,'received',@matched,@payload)",
                    new { pos = e.Position, id, wid = e.Str("webhookId"), at = e.OccurredAt, matched, payload = e.Data.GetProperty("payload").GetRawText() });
                var a = x.Query<(string State, string Definition)>("SELECT state, definition FROM automations WHERE member_id=@id", new { id }).FirstOrDefault();
                if (!matched || a.State != "on") break;
                var trigger = AutomationDefinition.Parse(a.Definition).Trigger;
                x.Execute("INSERT OR IGNORE INTO automation_todo(automation_id, post_id, position, channel_id, author_id, key, skip) VALUES (@id,NULL,@pos,@ch,NULL,@key,NULL)",
                    new { id, pos = e.Position, ch = trigger.ChannelId, key = trigger.KeyOf(e.Data.GetProperty("payload")) });
                break;
            }
            // CoWork's own triggers: a reaction (by a person, the emoji it watches for), a thread resolved, an ask that waited (recorded by the
            // clock: AskWaited), someone joining the project. Each in the automation's channel, or anywhere in its project
            case "ReactionAdded":
            {
                var channelId = e.Long("channelId");
                if (x.Scalar<string?>("SELECT kind FROM members WHERE id=@a", new { a = e.ActorId }) != "person") break;
                var post = e.Long("postId");
                foreach (var (id, t) in OnIn(x, "reaction", channelId))
                    if (t.Emoji == e.Str("emoji"))
                        // a reaction on a post one of its own runs made never starts it again (the loop guard), and says so
                        ToDo(x, id, post, e.Position, channelId, e.ActorId, $"post:{post}", MadeByItsRun(x.Conn, id, post, x.Tx) ? AutomationRuns.OwnRun : null);
                break;
            }
            case "ThreadResolved":
            {
                var root = ThreadProjection.ThreadOf(e);
                var channelId = e.LongOrNull("channelId") ?? x.Scalar<long>("SELECT channel_id FROM posts WHERE id=@root", new { root });
                foreach (var (id, t) in OnIn(x, "resolved", channelId))
                {
                    if (t.ResolvedBy is { } by && e.LongOrNull("agentId") != by) continue;
                    // a thread one of its own runs works in: resolving it never starts it again (the loop guard), and says so
                    var own = x.Scalar<int>("SELECT COUNT(*) FROM automation_runs WHERE automation_id=@id AND thread_id=@root", new { id, root }) > 0;
                    ToDo(x, id, root, e.Position, channelId, e.ActorId, null, own ? AutomationRuns.OwnRun : null);
                }
                break;
            }
            case "AskWaited":
                if (x.Scalar<string?>("SELECT state FROM automations WHERE member_id=@id", new { id = e.Long("automationId") }) == "on")
                    ToDo(x, e.Long("automationId"), e.Long("postId"), e.Position, e.Long("channelId"), e.LongOrNull("waitingFor"), null, null);
                break;
            case "ProjectMemberAdded":
            {
                var (project, member) = (e.Long("projectId"), e.Long("memberId"));
                if (!Joins(x.Conn, e.Position, project, member, x.Tx)) break;
                foreach (var (id, def) in x.Query<(long Id, string Definition)>("SELECT member_id, definition FROM automations WHERE project_id=@project AND state='on'", new { project }))
                    if (AutomationDefinition.Parse(def).Trigger is { Kind: "joined" } t)
                        ToDo(x, id, null, e.Position, t.ChannelId, member, null, null);
                break;
            }
            // a form filled in: the post with its answers is an item of the to-do, by whoever filled it in
            case "FormFilledIn":
            {
                var id = e.Long("automationId");
                if (x.Scalar<string?>("SELECT state FROM automations WHERE member_id=@id", new { id }) != "on") break;
                x.Execute("INSERT OR IGNORE INTO automation_todo(automation_id, post_id, position, channel_id, author_id, key, skip) VALUES (@id,@post,@pos,@ch,@by,NULL,NULL)",
                    new { id, post = e.Long("postId"), pos = e.Position, ch = e.Long("channelId"), by = e.ActorId });
                break;
            }
            case "WebhookRefused":
                x.Execute("INSERT OR IGNORE INTO automation_deliveries(position, automation_id, webhook_id, at, state, reason) VALUES (@pos,@id,@wid,@at,'refused',@reason)",
                    new { pos = e.Position, id = e.Long("automationId"), wid = e.Str("webhookId"), at = e.OccurredAt, reason = e.Str("reason") });
                break;
            // an outgoing webhook's tries; Try again leaves it one more
            case "WebhookSent":
            case "WebhookFailed":
                x.Execute("UPDATE automation_run_steps SET tries=@try, last_try_at=@at WHERE automation_id=@a AND n=@n AND k=@k",
                    new { a = e.Long("automationId"), n = e.Long("n"), k = e.Long("k"), @try = e.Long("try"), at = e.OccurredAt });
                break;
            case "StepRetried":
            {
                var (a, n, k) = (e.Long("automationId"), e.Long("n"), e.Long("k"));
                x.Execute("UPDATE automation_run_steps SET state='sent', why=NULL, tries=@last, last_try_at=NULL WHERE automation_id=@a AND n=@n AND k=@k", new { a, n, k, last = AutomationRuns.WebhookTries - 1 });
                x.Execute("UPDATE automation_runs SET state='running', ended_at=NULL, why=NULL WHERE automation_id=@a AND n=@n", new { a, n });
                break;
            }
            // a schedule came due: an item of the to-do with no post (its runs start a thread in the schedule's channel)
            case "ScheduleDue":
            {
                var id = e.Long("automationId");
                x.Execute("UPDATE automations SET last_due=MAX(COALESCE(last_due,0), @due) WHERE member_id=@id", new { id, due = e.Long("due") });
                if (x.Scalar<string?>("SELECT state FROM automations WHERE member_id=@id", new { id }) != "on") break;
                x.Execute("INSERT OR IGNORE INTO automation_todo(automation_id, post_id, position, channel_id, author_id, key, skip) VALUES (@id,NULL,@pos,@ch,NULL,NULL,NULL)",
                    new { id, pos = e.Position, ch = e.Long("channelId") });
                break;
            }
            case "AutomationTurnedOff":
                x.Execute("UPDATE automations SET state='off', paused_why=NULL, paused_at=NULL WHERE member_id=@id", new { id = e.Long("automationId") });
                break;
            case "AutomationPaused":
                x.Execute("UPDATE automations SET state='paused', paused_why=@why, paused_at=@at WHERE member_id=@id", new { id = e.Long("automationId"), why = e.Str("reason"), at = e.OccurredAt });
                break;

            // the to-do: a post that matches an automation that is on, watching its channel
            case "MessagePosted":
            {
                var channelId = e.Long("channelId");
                var on = x.Query<(long Id, string Definition)>("SELECT member_id, definition FROM automations WHERE channel_id=@channelId AND state='on'", new { channelId }).ToList();
                if (on.Count == 0) break;
                var authorKind = x.Scalar<string?>("SELECT kind FROM members WHERE id=@a", new { a = e.ActorId });
                var run = e.Str("run");
                var body = e.Str("body") ?? "";
                foreach (var (id, json) in on)
                {
                    var trigger = AutomationDefinition.Parse(json).Trigger;
                    if (!trigger.Fits(channelId, e.LongOrNull("threadId"), body, e.ActorId, authorKind)) continue;
                    // the loop guard: a post a run made, or an automation's, never starts a run; its own say so (RunSkipped), others' are left out
                    var own = e.ActorId == id || run?.StartsWith($"run-{id}-") == true;
                    if (!own && (run is not null || authorKind == "automation")) continue;
                    x.Execute("INSERT OR IGNORE INTO automation_todo(automation_id, post_id, position, channel_id, author_id, key, skip) VALUES (@id,@post,@pos,@channelId,@a,@key,@skip)",
                        new { id, post = e.Long("postId"), pos = e.Position, channelId, a = e.ActorId, key = trigger.KeyOf(body, e.ActorId), skip = own ? AutomationRuns.OwnRun : null });
                }
                break;
            }

            // run states
            case "RunStarted":
            case "RunGrouped":
            case "RunSkipped":
            {
                var (a, n) = (e.Long("automationId"), e.Long("n"));
                // the item the run took: found by the event that put it on the to-do (a post, or a schedule's due time)
                x.Execute("DELETE FROM automation_todo WHERE automation_id=@a AND (position=@cause OR post_id=@post)", new { a, cause = e.Causation, post = e.LongOrNull("postId") });
                var state = e.Type switch { "RunStarted" => "running", "RunGrouped" => "grouped", _ => "skipped" };
                x.Execute(@"INSERT INTO automation_runs(automation_id, n, version, state, post_id, thread_id, for_id, answers, started_at, ended_at, why, key, joined)
                            VALUES (@a,@n,@version,@state,@post,@thread,@for,@answers,@at,@ended,@why,@key,@joined)",
                    new { a, n, version = e.Long("version"), state, post = e.LongOrNull("postId"), thread = e.LongOrNull("threadId"), @for = e.LongOrNull("forId"), answers = e.Str("answers") ?? "person",
                        at = e.OccurredAt, ended = e.Type == "RunStarted" ? (long?)null : e.OccurredAt, why = e.Str("reason"), key = e.Str("key"), joined = e.LongOrNull("joined") });
                x.Execute("UPDATE automations SET runs=MAX(runs, @n) WHERE member_id=@a", new { a, n });
                break;
            }
            case "StepSent":
                x.Execute(@"INSERT OR REPLACE INTO automation_run_steps(automation_id, n, k, kind, state, post_id, agent_id, at) VALUES (@a,@n,@k,@kind,'sent',@post,@agent,@at)",
                    new { a = e.Long("automationId"), n = e.Long("n"), k = e.Long("k"), kind = e.Str("kind"), post = e.LongOrNull("postId"), agent = e.LongOrNull("agentId"), at = e.OccurredAt });
                break;
            case "StepDone" when e.Bool("opensThread"):
                x.Execute("UPDATE automation_runs SET thread_id=@t WHERE automation_id=@a AND n=@n AND thread_id IS NULL", new { a = e.Long("automationId"), n = e.Long("n"), t = e.LongOrNull("posted") });
                goto case "StepFailed";
            case "StepDone":
            case "StepFailed":
                x.Execute("UPDATE automation_run_steps SET state=@state, why=@why, at=@at, post_id=COALESCE(@post, post_id) WHERE automation_id=@a AND n=@n AND k=@k",
                    new { a = e.Long("automationId"), n = e.Long("n"), k = e.Long("k"), state = e.Type == "StepDone" ? "done" : "failed", why = e.Str("reason") ?? e.Str("outcome"), at = e.OccurredAt, post = e.LongOrNull("posted") });
                break;
            // an approval: its card is a post in the run's thread that looks like an ask, answered only by who answers for the run
            case "ApprovalAsked":
            {
                var (a, n, k) = (e.Long("automationId"), e.Long("n"), e.Long("k"));
                x.Execute("UPDATE automation_run_steps SET state='waiting', post_id=@post, at=@at WHERE automation_id=@a AND n=@n AND k=@k", new { a, n, k, post = e.Long("postId"), at = e.OccurredAt });
                var meta = new System.Text.Json.Nodes.JsonObject
                {
                    ["approval"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["automationId"] = a, ["name"] = e.Str("name"), ["n"] = n, ["k"] = k, ["steps"] = e.LongOrNull("steps"), ["yes"] = e.Str("yes"), ["no"] = e.Str("no"),
                        ["forId"] = e.LongOrNull("forId"), ["forName"] = e.Str("forName"), ["expiresAt"] = e.LongOrNull("expiresAt"), ["status"] = "pending",
                    },
                };
                x.Execute("INSERT INTO posts(id, channel_id, thread_id, author_id, body, kind, meta, created_at, position) VALUES (@id,@ch,@t,@by,@body,'approval',@meta,@at,@pos)",
                    new { id = e.Long("postId"), ch = e.Long("channelId"), t = e.Long("threadId"), by = a, body = e.Str("question"), meta = meta.ToJsonString(), at = e.OccurredAt, pos = e.Position });
                break;
            }
            case "ApprovalGiven":
            case "ApprovalDeclined":
            case "ApprovalExpired":
                x.Execute("UPDATE automation_run_steps SET state='answered' WHERE automation_id=@a AND n=@n AND k=@k AND state='waiting'", new { a = e.Long("automationId"), n = e.Long("n"), k = e.Long("k") });
                x.Execute("UPDATE posts SET meta=json_set(meta, '$.approval.status', @status, '$.approval.answeredBy', @by, '$.approval.answeredAt', @at), position=@pos WHERE id=@post",
                    new { post = e.Long("postId"), status = e.Type switch { "ApprovalGiven" => "given", "ApprovalDeclined" => "declined", _ => "expired" }, by = e.ActorId, at = e.OccurredAt, pos = e.Position });
                break;
            case "RunFinished":
            case "RunFailed":
                x.Execute("UPDATE automation_runs SET state=@state, ended_at=@at, why=@why WHERE automation_id=@a AND n=@n",
                    new { a = e.Long("automationId"), n = e.Long("n"), state = e.Type == "RunFinished" ? "finished" : "failed", at = e.OccurredAt, why = e.Str("reason") });
                break;
        }
    }

    static AutomationDefinition Definition(StoredEvent e) => new(
        e.Data.GetProperty("trigger").Deserialize<Trigger>(JsonOptions)!,
        e.Data.GetProperty("steps").Deserialize<Step[]>(JsonOptions)!,
        e.Data.GetProperty("whoAnswers").Deserialize<WhoAnswers>(JsonOptions)!,
        e.Data.TryGetProperty("runsAnHour", out var limit) && limit.ValueKind == JsonValueKind.Number ? limit.GetInt32() : AutomationDefinition.DefaultRunsAnHour);

    static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>The automations that are on, of a trigger kind, whose scope holds the channel (theirs, or any of their project's).</summary>
    /// <summary>Whether a person added to a project at a position joins it, rather than getting a new role (how a role changes): no earlier add
    /// since they last left.</summary>
    public static bool Joins(System.Data.IDbConnection c, long position, long project, long member, System.Data.IDbTransaction? tx = null)
    {
        var args = new { position, project, member };
        var added = c.ExecuteScalar<long?>(@"SELECT MAX(position) FROM events WHERE type='ProjectMemberAdded' AND position<@position AND json_extract(data,'$.projectId')=@project AND json_extract(data,'$.memberId')=@member", args, tx);
        var left = c.ExecuteScalar<long?>(@"SELECT MAX(position) FROM events WHERE type='ProjectMemberRemoved' AND position<@position AND json_extract(data,'$.projectId')=@project AND json_extract(data,'$.memberId')=@member", args, tx);
        return added is null || left is not null && left > added;
    }

    /// <summary>Whether a post was made in one of an automation's runs: its MessagePosted carries one of its run streams.</summary>
    public static bool MadeByItsRun(System.Data.IDbConnection c, long automation, long post, System.Data.IDbTransaction? tx = null)
    {
        var (channel, thread) = c.QueryFirstOrDefault<(long, long?)>("SELECT channel_id, thread_id FROM posts WHERE id=@post", new { post }, tx);
        return c.ExecuteScalar<int>(@"SELECT COUNT(*) FROM events WHERE stream_id IN (@top, @reply) AND type='MessagePosted' AND json_extract(data,'$.postId')=@post
            AND json_extract(data,'$.run') LIKE @runs", new { top = $"channel-{channel}", reply = $"thread-{thread}", post, runs = $"run-{automation}-%" }, tx) > 0;
    }

    static IEnumerable<(long Id, Trigger Trigger)> OnIn(ProjectionContext x, string kind, long channelId)
    {
        var project = x.Scalar<long?>("SELECT project_id FROM channels WHERE id=@channelId", new { channelId });
        if (project is null) return [];
        return x.Query<(long Id, string Definition)>("SELECT member_id, definition FROM automations WHERE project_id=@project AND state='on'", new { project })
            .Select(a => (a.Id, AutomationDefinition.Parse(a.Definition).Trigger)).Where(a => a.Trigger.Kind == kind && a.Trigger.InScope(channelId, project, project.Value)).ToList();
    }

    static void ToDo(ProjectionContext x, long id, long? postId, long position, long channelId, long? authorId, string? key, string? skip) =>
        x.Execute("INSERT OR IGNORE INTO automation_todo(automation_id, post_id, position, channel_id, author_id, key, skip) VALUES (@id,@postId,@position,@channelId,@authorId,@key,@skip)",
            new { id, postId, position, channelId, authorId, key, skip });
}
