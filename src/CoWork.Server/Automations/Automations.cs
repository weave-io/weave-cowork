using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>An automation as stored (<c>automations</c>): its latest version.</summary>
public sealed class AutomationRow
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public string Name { get; set; } = "";
    public int Version { get; set; }
    public string State { get; set; } = "off";
    public string Definition { get; set; } = "{}";
    public long? ChannelId { get; set; }
    public long MadeBy { get; set; }
    public long MadeAt { get; set; }
    public long SavedBy { get; set; }
    public long SavedAt { get; set; }
    public int Runs { get; set; }
    public long? DraftedBy { get; set; }
    public string? PausedWhy { get; set; }
    public long? PausedAt { get; set; }
    public long? DraftedIn { get; set; }

    public bool On => State == "on";
    public AutomationDefinition Parsed => AutomationDefinition.Parse(Definition);
}

/// <summary>
/// Automations (the Automations context): work that starts without a mention. A lead of the project saves an automation (AutomationSaved, a
/// new version each time, in <c>automation-{id}</c>), turns it on (AutomationTurnedOn) and off (AutomationTurnedOff). Everyone in the project
/// sees them. Saving checks what a run will need: the watched channel is in the project; each agent a step gives work to is enabled in the
/// project and can see that channel (Give work doesn't check the channel, so this does); and whoever answers is in the project.
/// </summary>
public sealed class Automations(Db db, IEventStore store, ServerSecrets secrets)
{
    /// <summary>Where an automation's signing secrets are kept (server_secrets, encrypted): its incoming webhook's, the one it replaced, and the
    /// one its outgoing webhooks are signed with.</summary>
    public static string HookSecret(long id) => $"automation_hook_{id}";
    public static string OldHookSecret(long id) => $"automation_hook_{id}_old";
    public static string SigningSecret(long id) => $"automation_sign_{id}";
    public static readonly TimeSpan OldSecretWorks = TimeSpan.FromHours(24);

    /// <summary>The hosts outgoing webhooks may call, as an admin set them (Server settings).</summary>
    public static IReadOnlyList<string> AllowedHosts(Microsoft.Data.Sqlite.SqliteConnection c) =>
        System.Text.Json.JsonSerializer.Deserialize<string[]>(c.ExecuteScalar<string?>("SELECT value FROM settings WHERE key='webhook_hosts'") ?? "[]") ?? [];

    public const int MaxName = 60, MaxContains = 200, MaxInstruction = 4000, MaxSteps = 10;
    public const string Select = @"SELECT member_id AS Id, project_id, name, version, state, definition, channel_id, made_by, made_at, saved_by, saved_at, runs, drafted_by, drafted_in, paused_why, paused_at FROM automations";

    public static string Stream(long id) => $"automation-{id}";
    /// <summary>The handle of an automation's row in members: one no person or agent can have, so no mention can name it.</summary>
    public static string Handle(long id) => $"automation:{id}";

    public static AutomationRow? Find(SqliteConnection c, long id) => c.QueryFirstOrDefault<AutomationRow>(Select + " WHERE member_id=@id", new { id });
    public static IReadOnlyList<AutomationRow> InProject(SqliteConnection c, long projectId) =>
        c.Query<AutomationRow>(Select + " WHERE project_id=@projectId ORDER BY name COLLATE NOCASE, member_id", new { projectId }).ToList();

    /// <param name="Secrets">Signing secrets made by this save, shown once: "incoming" (its webhook's), "outgoing" (its outgoing webhooks').</param>
    public sealed record Outcome(int Status, string? Refused, long? Id = null, Dictionary<string, string>? Secrets = null);

    // ---- Save automation, Turn on, Turn off: leads of the project ----

    public Outcome Save(long projectId, long? id, AutomationBody b, long by)
    {
        using (var c = db.Open())
        {
            if (!Access.CanSeeProject(c, projectId, by)) return new(404, "No such project.");
            if (!Access.IsLead(c, projectId, by)) return new(403, "Only the project's leads can change automations.");
            if (id is { } existing && Find(c, existing)?.ProjectId != projectId) return new(404, "No such automation.");
        }
        var (name, def, error) = Checked(projectId, b);
        if (error is not null) return new(400, error);
        long saved = 0; string? refused = null;
        // a webhook trigger gets an address and a secret, and outgoing webhooks a signing secret, the first time they're needed; shown once
        var incoming = StandardWebhooks.NewSecret(); var outgoing = StandardWebhooks.NewSecret();
        Dictionary<string, string> made = new();
        store.Append(d =>
        {
            made = new();
            refused = d.Scalar<int>("SELECT COUNT(*) FROM automations WHERE project_id=@projectId AND name=@name COLLATE NOCASE AND member_id IS NOT @id", new { projectId, name, id }) > 0
                ? $"There's already an automation called {name} in this project." : null;
            if (refused is not null) return [];
            saved = id ?? d.NextId("members");            // its row in members, so what it posts has an author (never a member: see 042_automations.sql)
            var version = (d.Scalar<int?>("SELECT version FROM automations WHERE member_id=@saved", new { saved }) ?? 0) + 1;
            var hookId = d.Scalar<string?>("SELECT hook_id FROM automations WHERE member_id=@saved", new { saved });
            if (def!.Trigger.IsWebhook && hookId is null)
            {
                hookId = "wh_" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                ServerSecrets.Write(d, HookSecret(saved), secrets.Protect(HookSecret(saved), incoming));
                made["incoming"] = incoming;
            }
            if (def.Steps.Any(s => s.Kind == "webhook") && d.Scalar<int>("SELECT COUNT(*) FROM server_secrets WHERE key=@k", new { k = SigningSecret(saved) }) == 0)
            {
                ServerSecrets.Write(d, SigningSecret(saved), secrets.Protect(SigningSecret(saved), outgoing));
                made["outgoing"] = outgoing;
            }
            return [new NewEvent(Stream(saved), "AutomationSaved", new
            {
                automationId = saved, projectId, version, name, trigger = def.Trigger, steps = def.Steps, whoAnswers = def.WhoAnswers, runsAnHour = def.RunsAnHour,
                hookId = def.Trigger.IsWebhook ? hookId : null,
            }, by)];
        });
        return refused is not null ? new(409, refused) : new(200, null, saved, made.Count > 0 ? made : null);
    }

    /// <summary>New secret: a webhook's signing secret is replaced (shown once); the old one keeps working for 24 hours, so the sender can change
    /// over. Leads only. WebhookSecretChanged, with until when the old one works.</summary>
    public Outcome NewSecret(long projectId, long id, long by)
    {
        AutomationRow? row;
        using (var c = db.Open())
        {
            if (!Access.CanSeeProject(c, projectId, by)) return new(404, "No such project.");
            row = Find(c, id);
            if (row is null || row.ProjectId != projectId) return new(404, "No such automation.");
            if (!Access.IsLead(c, projectId, by)) return new(403, "Only the project's leads can change automations.");
            if (!row.Parsed.Trigger.IsWebhook) return new(400, "Only a webhook has a signing secret.");
        }
        var fresh = StandardWebhooks.NewSecret();
        string? current;
        using (var c = db.Open()) current = secrets.Read(c, HookSecret(id)).Value;
        store.Append(d =>
        {
            if (current is not null) ServerSecrets.Write(d, OldHookSecret(id), secrets.Protect(OldHookSecret(id), current));
            ServerSecrets.Write(d, HookSecret(id), secrets.Protect(HookSecret(id), fresh));
            return [new NewEvent(Stream(id), "WebhookSecretChanged", new { automationId = id, oldWorksUntil = Db.Now() + (long)OldSecretWorks.TotalMilliseconds }, by)];
        });
        return new(200, null, id, new() { ["incoming"] = fresh });
    }

    /// <summary>The hosts outgoing webhooks may call: admins set them. WebhookHostsChanged in server-webhooks.</summary>
    public Outcome SetAllowedHosts(string[]? hosts, long by)
    {
        using (var c = db.Open()) if (!Access.IsAdmin(c, by)) return new(403, "Only admins can do that.");
        var list = (hosts ?? []).Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0).Distinct().ToArray();
        if (list.Any(h => h.Contains('/') || h.Contains(' ') || h.Length > 253)) return new(400, "A host is a name like status.lumen.dev (with :port if it isn't the usual one), not an address.");
        store.Append([new NewEvent("server-webhooks", "WebhookHostsChanged", new { hosts = list }, by)]);
        return new(200, null);
    }

    /// <summary>Draft automation: an agent drafts one for the project of the thread it works in (cowork_draft_automation). The same checks as
    /// Save; it stays a draft, doing nothing, until a lead turns it on. AutomationDrafted, and a card in the thread as the automation.</summary>
    public Outcome Draft(long projectId, AutomationBody b, long agentId, long threadId, long forPerson)
    {
        var (name, def, error) = Checked(projectId, b);
        if (error is not null) return new(400, error);
        long saved = 0; string? refused = null;
        store.Append(d =>
        {
            refused = d.Scalar<int>("SELECT COUNT(*) FROM automations WHERE project_id=@projectId AND name=@name COLLATE NOCASE", new { projectId, name }) > 0
                ? $"There's already an automation called {name} in this project." : null;
            if (refused is not null) return [];
            saved = d.NextId("members");
            var root = d.Query<PostRow>("SELECT * FROM posts WHERE id=@threadId", new { threadId }).Single();
            var batch = new Batch();
            var drafted = batch.Add(new NewEvent(Stream(saved), "AutomationDrafted", new
            {
                automationId = saved, projectId, version = 1, name, trigger = def!.Trigger, steps = def.Steps, whoAnswers = def.WhoAnswers, runsAnHour = def.RunsAnHour, draftedBy = agentId, threadId,
            }, agentId, forPerson));
            // its card in the thread, by the automation (an author that never starts anything)
            batch.Add(new NewEvent($"thread-{threadId}", "MessagePosted", new
            {
                postId = d.NextId("posts"), channelId = root.ChannelId, threadId, body = name, mentions = Array.Empty<string>(),
                automation = new { id = saved, name, kind = "draft", draftedBy = agentId, projectId },
            }, saved, forPerson, CausedByIndex: drafted));
            return batch.Events;
        });
        return refused is not null ? new(409, refused) : new(200, null, saved);
    }

    public Outcome TurnOn(long projectId, long id, long by) => Turn(projectId, id, by, on: true);
    public Outcome TurnOff(long projectId, long id, long by) => Turn(projectId, id, by, on: false);

    Outcome Turn(long projectId, long id, long by, bool on)
    {
        AutomationRow? row;
        using (var c = db.Open())
        {
            if (!Access.CanSeeProject(c, projectId, by)) return new(404, "No such project.");
            row = Find(c, id);
            if (row is null || row.ProjectId != projectId) return new(404, "No such automation.");
            if (!Access.IsLead(c, projectId, by)) return new(403, "Only the project's leads can turn automations on or off.");
        }
        if (on ? row.On : row.State == "off") return new(200, null, id);
        if (on && Unrunnable(projectId, row.Parsed) is { } why) return new(400, why);       // what changed since it was saved (an agent taken out)
        // an agent's draft of a webhook has no address and no secret: the lead who turns it on gets them, the secret shown once (as Save does)
        var incoming = StandardWebhooks.NewSecret();
        Dictionary<string, string> made = new();
        store.Append(d =>
        {
            made = new();
            string? hookId = null;
            if (on && row.Parsed.Trigger.IsWebhook && d.Scalar<string?>("SELECT hook_id FROM automations WHERE member_id=@id", new { id }) is null)
            {
                hookId = "wh_" + Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
                ServerSecrets.Write(d, HookSecret(id), secrets.Protect(HookSecret(id), incoming));
                made["incoming"] = incoming;
            }
            return [new NewEvent(Stream(id), on ? "AutomationTurnedOn" : "AutomationTurnedOff", hookId is null ? new { automationId = id, version = row.Version } : new { automationId = id, version = row.Version, hookId }, by)];
        });
        return new(200, null, id, made.Count > 0 ? made : null);
    }

    // ---- checks ----

    /// <summary>Save's checks, for an automation that may not be saved (Try it on past events).</summary>
    public (string? Name, AutomationDefinition? Def, string? Error) Check(long projectId, AutomationBody b) => Checked(projectId, b);

    (string? Name, AutomationDefinition? Def, string? Error) Checked(long projectId, AutomationBody b)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length == 0) return (null, null, "Give the automation a name, like Triage failed deploys.");
        if (name.Length > MaxName) return (null, null, $"That name is too long ({MaxName} characters at most).");
        if (b.Trigger is not { } t || t.Kind is not ("post" or "schedule" or "webhook" or "form" or "reaction" or "resolved" or "waiting" or "joined"))
            return (null, null, "Pick what starts it: a post, a reaction, a resolved thread, an ask that waits, someone joining, a form, a schedule or a webhook.");
        // a reaction, a resolved thread or an ask that waits may be anywhere in the project (no channel: 0)
        if (t.Kind is "reaction" or "resolved" or "waiting" && t.ChannelId is null) t = t with { ChannelId = 0 };
        string? emoji = null; int? wait = null;
        if (t.Kind == "reaction")
        {
            emoji = (t.Emoji ?? "").Trim();
            if (emoji.Length is 0 or > 16) return (null, null, "Pick the emoji it watches for.");
            if (emoji is Reactions.TookIt or Signals.Resolve or Signals.Stop) return (null, null, "👀, ✅ and 🛑 are signals agents act on. Pick another emoji.");
        }
        if (t.Kind == "waiting")
        {
            wait = t.WaitMinutes ?? 60;
            if (wait is < 1 or > 10080) return (null, null, "An ask waits 1 minute to 7 days.");
        }
        FormSpec? form = null;
        if (t.Kind == "form")
        {
            var title = (t.Form?.Title ?? "").Trim();
            if (title.Length is 0 or > 80) return (null, null, "Give the form a title, like Report a checkout bug (80 characters at most).");
            var questions = (t.Form?.Questions ?? []).Where(q => !string.IsNullOrWhiteSpace(q.Label)).Select(q => q with { Label = q.Label.Trim() }).ToArray();
            if (questions.Length is 0 or > 12) return (null, null, "A form asks 1 to 12 questions.");
            if (questions.Any(q => q.Label.Length > 120)) return (null, null, "A question is 120 characters at most.");
            form = new FormSpec(title, questions);
        }
        var schedule = t.Kind == "schedule";
        var webhook = t.Kind == "webhook";
        if (t.ChannelId is not { } channelId) return (null, null, schedule || webhook ? "Pick the channel its runs post in." : form is not null ? "Pick the channel the form is in." : "Pick the channel it watches.");
        Condition[]? where = null; string? groupField = null;
        if (webhook)
        {
            where = (t.Where ?? []).Where(w => !string.IsNullOrWhiteSpace(w.Field)).Select(w => new Condition(w.Field.Trim(), (w.EqualTo ?? "").Trim())).ToArray();
            if (where.Length > 10 || where.Any(w => w.Field.Length > 100 || w.EqualTo.Length > 200)) return (null, null, "Up to 10 conditions, each a field and a value.");
            groupField = t.GroupBy == "field" && !string.IsNullOrWhiteSpace(t.GroupField) ? t.GroupField.Trim() : null;
        }
        int[]? days = null; string? at = null, zone = null;
        if (schedule)
        {
            days = (t.Days ?? []).Distinct().Order().ToArray();
            if (days.Length == 0 || days.Any(d => d is < 0 or > 6)) return (null, null, "Pick the days it runs on.");
            if (!TimeOnly.TryParseExact(t.At ?? "", "HH:mm", out var time)) return (null, null, "Say the time it runs at, like 16:00.");
            at = time.ToString("HH:mm");
            zone = string.IsNullOrWhiteSpace(t.TimeZone) ? null : t.TimeZone.Trim();
            if (zone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) return (null, null, $"{zone} isn't a time zone this server knows (like Europe/Amsterdam).");
        }
        var own = t.Kind is "reaction" or "resolved" or "waiting" or "joined";
        var author = schedule || webhook || form is not null || own ? "anyone" : t.Author?.Kind ?? "anyone";
        if (author is not ("anyone" or "person" or "service")) return (null, null, "A post's author is anyone, a person or a service.");
        if (!schedule && !webhook && form is null && !own && author != "anyone" && t.Author?.Id is null) return (null, null, author == "person" ? "Pick whose posts it watches." : "Pick the service whose posts it watches.");
        var contains = string.IsNullOrWhiteSpace(t.Contains) ? null : t.Contains.Trim();
        if (contains is { Length: > MaxContains }) return (null, null, $"Those words are too long ({MaxContains} characters at most).");
        var groupBy = string.IsNullOrWhiteSpace(t.GroupBy) || t.GroupBy == "none" ? null : t.GroupBy;
        if (groupBy is not (null or "commit" or "author" or "field")) return (null, null, "Posts go to the same thread by their commit or their author.");
        var window = t.WindowMinutes ?? Trigger.DefaultWindow;
        if (window is < 1 or > 1440) return (null, null, "The window is 1 minute to 24 hours.");
        var runsAnHour = b.RunsAnHour ?? AutomationDefinition.DefaultRunsAnHour;
        if (runsAnHour is < 1 or > 100) return (null, null, "An automation runs 1 to 100 times an hour.");
        var steps = b.Steps ?? [];
        if (steps.Length == 0) return (null, null, "Add a step: what it does.");
        if (steps.Length > MaxSteps) return (null, null, $"An automation has {MaxSteps} steps at most.");
        var parsed = new List<Step>();
        foreach (var s in steps)
        {
            switch (s.Kind)
            {
                case "giveWork":
                {
                    if (s.AgentId is null) return (null, null, "Pick the agent to give the work to.");
                    var instruction = (s.Instruction ?? "").Trim();
                    if (instruction.Length == 0) return (null, null, "Say what the agent should do.");
                    if (instruction.Length > MaxInstruction) return (null, null, $"That instruction is too long ({MaxInstruction:N0} characters at most).");
                    parsed.Add(new Step("giveWork", s.AgentId, instruction));
                    break;
                }
                case "approval":
                {
                    var question = (s.Question ?? "").Trim();
                    if (question.Length == 0) return (null, null, "Say what the approval asks, like Post scribe's digest in #general?");
                    if (question.Length > 300) return (null, null, "That question is too long (300 characters at most).");
                    string Word(string? w, string fallback) => string.IsNullOrWhiteSpace(w) ? fallback : w.Trim()[..Math.Min(w.Trim().Length, 40)];
                    parsed.Add(new Step("approval", null, null, question, Word(s.Yes, "Approve"), Word(s.No, "Decline")));
                    break;
                }
                case "post":
                {
                    if (s.ChannelId is null) return (null, null, "Pick the channel it posts in.");
                    var text = string.IsNullOrWhiteSpace(s.Text) ? null : s.Text.Trim();
                    if (text is null && s.AnswerOf is null) return (null, null, "Say what it posts: some words, or an agent's answer.");
                    if (text is { Length: > MaxInstruction }) return (null, null, $"That's too long ({MaxInstruction:N0} characters at most).");
                    if (s.AnswerOf is { } k && (k < 1 || k > parsed.Count || parsed[k - 1].Kind != "giveWork")) return (null, null, "It posts the answer of an agent an earlier step gave work to.");
                    parsed.Add(new Step("post", null, null, ChannelId: s.ChannelId, Text: s.AnswerOf is null ? text : null, AnswerOf: s.AnswerOf));
                    break;
                }
                case "webhook":
                {
                    var url = (s.Url ?? "").Trim();
                    if (!Uri.TryCreate(url.Replace("{", "%7B").Replace("}", "%7D"), UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return (null, null, "A webhook's address is an https address, like https://status.lumen.dev/hooks/incident.");
                    if (url.Length > 2000) return (null, null, "That address is too long.");
                    parsed.Add(new Step("webhook", null, null, Url: url, WhenResolved: s.WhenResolved == true));
                    break;
                }
                default: return (null, null, "A step gives work to an agent, asks for approval, posts a message or sends to a webhook.");
            }
        }
        var who = b.WhoAnswers?.Kind ?? "person";
        if (who is not ("person" or "leads" or "caused")) return (null, null, "Who answers is a person, whoever caused it, or the project's leads.");
        if (who is "person" or "caused" && b.WhoAnswers?.PersonId is null) return (null, null, who == "caused" ? "Pick who answers when whoever caused it isn't a person." : "Pick who answers its agents' asks.");
        var def = new AutomationDefinition(own
                ? new Trigger(t.Kind, channelId, "anyone", null, null, false, null, window, Emoji: emoji, WaitMinutes: wait, ResolvedBy: t.Kind == "resolved" ? t.ResolvedBy : null)
            : form is not null
                ? new Trigger("form", channelId, "anyone", null, null, false, Form: form)
            : webhook
                ? new Trigger("webhook", channelId, "anyone", null, null, false, groupField is null ? null : "field", window, Where: where, GroupField: groupField)
            : schedule
                ? new Trigger("schedule", channelId, "anyone", null, null, false, null, Trigger.DefaultWindow, days, at, zone)
                : new Trigger("post", channelId, author, author == "anyone" ? null : t.Author!.Id, contains, t.NotAReply == true, groupBy, window),
            parsed.ToArray(), new WhoAnswers(who, who is "person" or "caused" ? b.WhoAnswers!.PersonId : null), runsAnHour);
        return Unrunnable(projectId, def) is { } why ? (null, null, why) : (name, def, null);
    }

    /// <summary>Why a run of this definition couldn't do what it says in the project, or null: the channel is the project's; the author exists;
    /// each agent is enabled in the project and can see the channel; who answers is in the project.</summary>
    string? Unrunnable(long projectId, AutomationDefinition def)
    {
        using var c = db.Open();
        // a trigger anywhere in the project: its agents' channels are checked when a run gives them the work
        var ch = def.Trigger.ChannelId == 0 ? null : Q.Channel(c, def.Trigger.ChannelId);
        if (def.Trigger.ChannelId != 0 && (ch is null || ch.ProjectId != projectId)) return "Pick a channel of this project.";
        if (ch is not null && ch.Kind != "text") return $"#{ch.Name} has no posts.";
        if (def.Trigger.Author == "person" && Access.ProjectRole(c, projectId, def.Trigger.AuthorId!.Value) is null && !Access.IsActivePerson(c, def.Trigger.AuthorId.Value))
            return "That person isn't here.";
        if (def.Trigger.Author == "service"
            && c.ExecuteScalar<int>("SELECT COUNT(*) FROM service_channels sc JOIN services s ON s.member_id=sc.service_id WHERE s.removed=0 AND sc.service_id=@s AND sc.channel_id=@ch", new { s = def.Trigger.AuthorId, ch = ch!.Id }) == 0)
            return $"That service doesn't post in #{ch!.Name}.";
        var allowed = AllowedHosts(c);
        foreach (var s in def.Steps.Where(s => s.Kind == "webhook"))
        {
            var host = new Uri(s.Url!.Replace("{", "%7B").Replace("}", "%7D")).Authority.ToLowerInvariant();
            if (!allowed.Contains(host) && !allowed.Contains(host.Split(':')[0])) return $"{host} isn't on the hosts outgoing webhooks may call. An admin adds it in Automations › Allowed hosts.";
        }
        foreach (var s in def.Steps.Where(s => s.Kind == "post"))
        {
            var to = Q.Channel(c, s.ChannelId!.Value);
            if (to is null || to.Kind != "text" || to.ProjectId != projectId && (to.ProjectId is not null || to.IsPrivate)) return "It posts in a channel of this project, or a public one.";
        }
        // a resolved thread, only when one agent resolved it: an agent that can work in the project
        if (def.Trigger.ResolvedBy is { } by && (Q.Member(c, by) is not { Kind: "agent", Removed: false }
                || c.ExecuteScalar<int>("SELECT COUNT(*) FROM work_grants WHERE project_id=@projectId AND agent_id=@by", new { projectId, by }) == 0))
            return "Pick an agent enabled in this project, or any agent.";
        foreach (var s in def.Steps.Where(s => s.Kind == "giveWork"))
        {
            var agent = Q.Member(c, s.AgentId!.Value);
            if (agent is null || agent.Kind != "agent" || agent.Removed) return "That agent doesn't exist.";
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM work_grants WHERE project_id=@projectId AND agent_id=@a", new { projectId, a = agent.Id }) == 0)
                return $"{agent.Handle} isn't enabled in this project. A lead can add it in the project's settings.";
            if (ch is not null && c.ExecuteScalar<int>("SELECT COUNT(*) FROM channel_audience WHERE channel_id=@ch AND member_id=@a", new { ch = ch.Id, a = agent.Id }) == 0)
                return $"{agent.Handle} can't see #{ch.Name}. Whoever manages #{ch.Name} can add it in the channel's settings.";
        }
        if (def.WhoAnswers.Kind is "person" or "caused" && Access.ProjectRole(c, projectId, def.WhoAnswers.PersonId!.Value) is null)
            return "Who answers has to be in the project.";
        return null;
    }
}
