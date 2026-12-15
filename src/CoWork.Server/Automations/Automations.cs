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
public sealed class Automations(Db db, IEventStore store)
{
    public const int MaxName = 60, MaxContains = 200, MaxInstruction = 4000, MaxSteps = 10;
    public const string Select = @"SELECT member_id AS Id, project_id, name, version, state, definition, channel_id, made_by, made_at, saved_by, saved_at, runs, drafted_by, drafted_in FROM automations";

    public static string Stream(long id) => $"automation-{id}";
    /// <summary>The handle of an automation's row in members: one no person or agent can have, so no mention can name it.</summary>
    public static string Handle(long id) => $"automation:{id}";

    public static AutomationRow? Find(SqliteConnection c, long id) => c.QueryFirstOrDefault<AutomationRow>(Select + " WHERE member_id=@id", new { id });
    public static IReadOnlyList<AutomationRow> InProject(SqliteConnection c, long projectId) =>
        c.Query<AutomationRow>(Select + " WHERE project_id=@projectId ORDER BY name COLLATE NOCASE, member_id", new { projectId }).ToList();

    public sealed record Outcome(int Status, string? Refused, long? Id = null);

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
        store.Append(d =>
        {
            refused = d.Scalar<int>("SELECT COUNT(*) FROM automations WHERE project_id=@projectId AND name=@name COLLATE NOCASE AND member_id IS NOT @id", new { projectId, name, id }) > 0
                ? $"There's already an automation called {name} in this project." : null;
            if (refused is not null) return [];
            saved = id ?? d.NextId("members");            // its row in members, so what it posts has an author (never a member: see 042_automations.sql)
            var version = (d.Scalar<int?>("SELECT version FROM automations WHERE member_id=@saved", new { saved }) ?? 0) + 1;
            return [new NewEvent(Stream(saved), "AutomationSaved", new
            {
                automationId = saved, projectId, version, name, trigger = def!.Trigger, steps = def.Steps, whoAnswers = def.WhoAnswers, runsAnHour = def.RunsAnHour,
            }, by)];
        });
        return refused is not null ? new(409, refused) : new(200, null, saved);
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
        if (row.On == on) return new(200, null, id);
        if (on && Unrunnable(projectId, row.Parsed) is { } why) return new(400, why);       // what changed since it was saved (an agent taken out)
        store.Append([new NewEvent(Stream(id), on ? "AutomationTurnedOn" : "AutomationTurnedOff", new { automationId = id, version = row.Version }, by)]);
        return new(200, null, id);
    }

    // ---- checks ----

    (string? Name, AutomationDefinition? Def, string? Error) Checked(long projectId, AutomationBody b)
    {
        var name = (b.Name ?? "").Trim();
        if (name.Length == 0) return (null, null, "Give the automation a name, like Triage failed deploys.");
        if (name.Length > MaxName) return (null, null, $"That name is too long ({MaxName} characters at most).");
        if (b.Trigger is not { } t || t.Kind is not ("post" or "schedule")) return (null, null, "Pick what starts it: a post in a channel, or a schedule.");
        var schedule = t.Kind == "schedule";
        if (t.ChannelId is not { } channelId) return (null, null, schedule ? "Pick the channel its runs start a thread in." : "Pick the channel it watches.");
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
        var author = schedule ? "anyone" : t.Author?.Kind ?? "anyone";
        if (author is not ("anyone" or "person" or "service")) return (null, null, "A post's author is anyone, a person or a service.");
        if (!schedule && author != "anyone" && t.Author?.Id is null) return (null, null, author == "person" ? "Pick whose posts it watches." : "Pick the service whose posts it watches.");
        var contains = string.IsNullOrWhiteSpace(t.Contains) ? null : t.Contains.Trim();
        if (contains is { Length: > MaxContains }) return (null, null, $"Those words are too long ({MaxContains} characters at most).");
        var groupBy = string.IsNullOrWhiteSpace(t.GroupBy) || t.GroupBy == "none" ? null : t.GroupBy;
        if (groupBy is not (null or "commit" or "author")) return (null, null, "Posts go to the same thread by their commit or their author.");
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
                default: return (null, null, "A step gives work to an agent, asks for approval or posts a message.");
            }
        }
        var who = b.WhoAnswers?.Kind ?? "person";
        if (who is not ("person" or "leads")) return (null, null, "Who answers is a person or the project's leads.");
        if (who == "person" && b.WhoAnswers?.PersonId is null) return (null, null, "Pick who answers its agents' asks.");
        var def = new AutomationDefinition(schedule
                ? new Trigger("schedule", channelId, "anyone", null, null, false, null, Trigger.DefaultWindow, days, at, zone)
                : new Trigger("post", channelId, author, author == "anyone" ? null : t.Author!.Id, contains, t.NotAReply == true, groupBy, window),
            parsed.ToArray(), new WhoAnswers(who, who == "person" ? b.WhoAnswers!.PersonId : null), runsAnHour);
        return Unrunnable(projectId, def) is { } why ? (null, null, why) : (name, def, null);
    }

    /// <summary>Why a run of this definition couldn't do what it says in the project, or null: the channel is the project's; the author exists;
    /// each agent is enabled in the project and can see the channel; who answers is in the project.</summary>
    string? Unrunnable(long projectId, AutomationDefinition def)
    {
        using var c = db.Open();
        var ch = Q.Channel(c, def.Trigger.ChannelId);
        if (ch is null || ch.ProjectId != projectId) return "Pick a channel of this project.";
        if (ch.Kind != "text") return $"#{ch.Name} has no posts.";
        if (def.Trigger.Author == "person" && Access.ProjectRole(c, projectId, def.Trigger.AuthorId!.Value) is null && !Access.IsActivePerson(c, def.Trigger.AuthorId.Value))
            return "That person isn't here.";
        if (def.Trigger.Author == "service"
            && c.ExecuteScalar<int>("SELECT COUNT(*) FROM service_channels sc JOIN services s ON s.member_id=sc.service_id WHERE s.removed=0 AND sc.service_id=@s AND sc.channel_id=@ch", new { s = def.Trigger.AuthorId, ch = ch.Id }) == 0)
            return $"That service doesn't post in #{ch.Name}.";
        foreach (var s in def.Steps.Where(s => s.Kind == "post"))
        {
            var to = Q.Channel(c, s.ChannelId!.Value);
            if (to is null || to.Kind != "text" || to.ProjectId != projectId && (to.ProjectId is not null || to.IsPrivate)) return "It posts in a channel of this project, or a public one.";
        }
        foreach (var s in def.Steps.Where(s => s.Kind == "giveWork"))
        {
            var agent = Q.Member(c, s.AgentId!.Value);
            if (agent is null || agent.Kind != "agent" || agent.Removed) return "That agent doesn't exist.";
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM work_grants WHERE project_id=@projectId AND agent_id=@a", new { projectId, a = agent.Id }) == 0)
                return $"{agent.Handle} isn't enabled in this project. A lead can add it in the project's settings.";
            if (c.ExecuteScalar<int>("SELECT COUNT(*) FROM channel_audience WHERE channel_id=@ch AND member_id=@a", new { ch = ch.Id, a = agent.Id }) == 0)
                return $"{agent.Handle} can't see #{ch.Name}. Whoever manages #{ch.Name} can add it in the channel's settings.";
        }
        if (def.WhoAnswers.Kind == "person" && Access.ProjectRole(c, projectId, def.WhoAnswers.PersonId!.Value) is null)
            return "Who answers has to be in the project.";
        return null;
    }
}
