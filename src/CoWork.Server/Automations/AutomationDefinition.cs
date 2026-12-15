using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>What a lead enters in the builder: the automation's name, its trigger (when, and its conditions: if), its steps (then) and who
/// answers for its runs. Saved as a new version each time.</summary>
public record AutomationBody(string? Name, TriggerBody? Trigger, StepBody[]? Steps, WhoAnswersBody? WhoAnswers, int? RunsAnHour = null);

/// <summary>When: "a post in a channel of the project" (kind "post"), optionally by a given author, whose text contains some words, that isn't a
/// reply in a thread.</summary>
public record TriggerBody(string? Kind, long? ChannelId, AuthorBody? Author, string? Contains, bool? NotAReply, string? GroupBy = null, int? WindowMinutes = null,
    int[]? Days = null, string? At = null, string? TimeZone = null, Condition[]? Where = null, string? GroupField = null, FormSpec? Form = null,
    string? Emoji = null, int? WaitMinutes = null, long? ResolvedBy = null);

/// <summary>A form (a trigger of kind "form"): its title and its questions, in a channel; filling it in posts the answers as the person.</summary>
public record FormSpec(string Title, FormQuestion[] Questions);
/// <summary>A form's question: what it asks, whether its answer may be long, and whether it must be answered.</summary>
public record FormQuestion(string Label, bool Long = false, bool Required = true);

/// <summary>A webhook's condition: the payload's <see cref="Field"/> (a dotted path, like alert.severity) equals <see cref="EqualTo"/>.</summary>
public record Condition(string Field, string EqualTo);

/// <summary>Who wrote the post: anyone, a person (by id) or a service (by id).</summary>
public record AuthorBody(string? Kind, long? Id);

/// <summary>Then: one command the run sends. "giveWork": give the trigger post's work to an agent, with an instruction. "approval": ask who
/// answers <see cref="Question"/>, with the two answers' words. "post": post in <see cref="ChannelId"/> fixed <see cref="Text"/> as the automation,
/// or (<see cref="AnswerOf"/>, a Give work step's number) that agent's last answer as the agent, via the automation.</summary>
public record StepBody(string? Kind, long? AgentId, string? Instruction, string? Question = null, string? Yes = null, string? No = null,
    long? ChannelId = null, string? Text = null, int? AnswerOf = null, string? Url = null, bool? WhenResolved = null);

/// <summary>Who answers its agents' asks: a named person ("person"), or the project's leads ("leads").</summary>
public record WhoAnswersBody(string? Kind, long? PersonId);

/// <summary>One version of an automation, as stored in AutomationSaved and read back from <c>automations.definition</c>.</summary>
public sealed record AutomationDefinition(Trigger Trigger, Step[] Steps, WhoAnswers WhoAnswers, int RunsAnHour = AutomationDefinition.DefaultRunsAnHour)
{
    /// <summary>Runs an hour per automation, unless a lead says otherwise (decided 15 December 2026).</summary>
    public const int DefaultRunsAnHour = 10;

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static AutomationDefinition Parse(string json) => JsonSerializer.Deserialize<AutomationDefinition>(json, Json)!;
    public static AutomationDefinition From(JsonElement e) => e.Deserialize<AutomationDefinition>(Json)!;
}

/// <summary>A post in <see cref="ChannelId"/>; <see cref="Author"/> "anyone", "person" or "service" (then <see cref="AuthorId"/>);
/// <see cref="Contains"/> words its text must contain (any case), or null; <see cref="NotAReply"/>: only posts that start a conversation.
/// <see cref="GroupBy"/>: what makes two posts the same work ("commit": the first commit-like word; "author"), or null; posts with the same key
/// within <see cref="WindowMinutes"/> of the open run go to its thread.</summary>
/// A schedule (<see cref="Kind"/> "schedule") is due on <see cref="Days"/> (0 Sunday … 6 Saturday) at <see cref="At"/> ("16:00") in
/// <see cref="TimeZone"/> (an IANA zone; the server's own when null); its runs start a thread in <see cref="ChannelId"/>.</summary>
/// A webhook (<see cref="Kind"/> "webhook") is a signed address; a delivery is the work when its payload meets <see cref="Where"/>, and
/// <see cref="GroupField"/> (with <see cref="GroupBy"/> "field") is the payload value that makes two deliveries the same work. Its runs post in
/// <see cref="ChannelId"/>.</summary>
/// A form (<see cref="Kind"/> "form") is <see cref="Form"/> in <see cref="ChannelId"/>: filling it in posts the answers as the person, and that
/// post is the work.</summary>
/// The rest of CoWork's own: "reaction" (someone reacts with <see cref="Emoji"/> to a post), "resolved" (a thread is resolved), "waiting" (an
/// agent's ask or an automation's approval waits longer than <see cref="WaitMinutes"/>), each in <see cref="ChannelId"/> or, when it is 0, in
/// any channel of the project; and "joined" (someone joins the project; its runs post in <see cref="ChannelId"/>).</summary>
public sealed record Trigger(string Kind, long ChannelId, string Author, long? AuthorId, string? Contains, bool NotAReply, string? GroupBy = null, int WindowMinutes = Trigger.DefaultWindow,
    int[]? Days = null, string? At = null, string? TimeZone = null, Condition[]? Where = null, string? GroupField = null, FormSpec? Form = null,
    string? Emoji = null, int? WaitMinutes = null, long? ResolvedBy = null)
{
    /// <summary>Whether something in <paramref name="channelId"/> (of <paramref name="projectId"/>) is in its scope: its channel, or any of the
    /// project's when it names none.</summary>
    public bool InScope(long channelId, long? channelProject, long projectId) => ChannelId == 0 ? channelProject == projectId : channelId == ChannelId;
    public bool IsForm => Kind == "form";
    public const int DefaultWindow = 30;
    public bool IsSchedule => Kind == "schedule";
    public bool IsWebhook => Kind == "webhook";

    /// <summary>Whether a webhook's payload meets its conditions.</summary>
    public bool Accepts(System.Text.Json.JsonElement payload) =>
        (Where ?? []).All(c => Payload.Value(payload, c.Field) is { } v && string.Equals(v, c.EqualTo, StringComparison.OrdinalIgnoreCase));

    /// <summary>A webhook delivery's grouping key: the value of its grouping field, or null.</summary>
    public string? KeyOf(System.Text.Json.JsonElement payload) => GroupBy == "field" && GroupField is { } f ? Payload.Value(payload, f) : null;

    /// <summary>The schedule's time zone: its own, or the server's.</summary>
    public TimeZoneInfo Zone() => TimeZone is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var z) ? z : TimeZoneInfo.Local;

    /// <summary>The schedule's latest due time at or before <paramref name="now"/> and after <paramref name="after"/> (both Unix milliseconds),
    /// or null when none fell between: what a clock that was away (the server down) runs once.</summary>
    public long? LatestDue(long after, long now)
    {
        if (!IsSchedule || Days is not { Length: > 0 } days || !TimeOnly.TryParse(At, out var at)) return null;
        var zone = Zone();
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(now), zone);
        for (var d = 0; d <= 7; d++)
        {
            var day = DateOnly.FromDateTime(local.Date).AddDays(-d);
            if (!days.Contains((int)day.DayOfWeek)) continue;
            var wall = day.ToDateTime(at);
            var due = new DateTimeOffset(wall, zone.GetUtcOffset(wall)).ToUnixTimeMilliseconds();
            if (due > now) continue;
            return due > after ? due : null;
        }
        return null;
    }

    /// <summary>When the schedule is next due after <paramref name="now"/>, for the builder and the draft card.</summary>
    public long? NextDue(long now)
    {
        for (var d = 1; d <= 8 * 24; d++)
            if (LatestDue(now, now + d * 3_600_000L) is { } due) return due;
        return null;
    }

    /// <summary>Whether a post matches the trigger and its conditions. A post caused by a run (one an automation posted, or one a run's step
    /// made) never does: the loop guard, whatever the automation says.</summary>
    public bool Matches(long channelId, long? threadId, string body, long? authorId, string? authorKind, bool causedByARun) =>
        !causedByARun && authorKind != "automation" && Fits(channelId, threadId, body, authorId, authorKind);

    /// <summary>Whether a post fits the trigger and its conditions, leaving the loop guard aside (so a post a run made can be told apart: it
    /// would have started a run, and didn't).</summary>
    public bool Fits(long channelId, long? threadId, string body, long? authorId, string? authorKind)
    {
        if (Kind != "post" || channelId != ChannelId) return false;
        if (NotAReply && threadId is not null) return false;
        if (Author != "anyone" && (authorId != AuthorId || authorKind != Author)) return false;
        return string.IsNullOrEmpty(Contains) || body.Contains(Contains, StringComparison.OrdinalIgnoreCase);
    }

    static readonly Regex Commit = new(@"(?<![0-9a-zA-Z])(?=[0-9a-f]*[0-9])[0-9a-f]{7,40}(?![0-9a-zA-Z])", RegexOptions.Compiled);

    /// <summary>The post's grouping key: its first commit-like word (7 to 40 hex digits, at least one a digit), or its author; null when the
    /// automation doesn't group, or the post has no such word.</summary>
    public string? KeyOf(string body, long? authorId) => GroupBy switch
    {
        "commit" => Commit.Match(body) is { Success: true } m ? m.Value : null,
        "author" => authorId is { } a ? $"author:{a}" : null,
        _ => null,
    };
}

/// <summary>A step: "giveWork" to <see cref="AgentId"/> with <see cref="Instruction"/>; "approval" asking <see cref="Question"/> (answered
/// <see cref="Yes"/> or <see cref="No"/>); "post" in <see cref="ChannelId"/>: <see cref="Text"/>, or the answer of the agent of Give work step
/// <see cref="AnswerOf"/>.</summary>
public sealed record Step(string Kind, long? AgentId, string? Instruction, string? Question = null, string? Yes = null, string? No = null,
    long? ChannelId = null, string? Text = null, int? AnswerOf = null, string? Url = null, bool WhenResolved = false);

/// <summary>A webhook's payload, read by dotted paths (alert.name, checks.0.status), as text.</summary>
public static class Payload
{
    public static string? Value(System.Text.Json.JsonElement e, string path)
    {
        foreach (var part in path.Split('.'))
        {
            if (e.ValueKind == System.Text.Json.JsonValueKind.Object && e.TryGetProperty(part, out var next)) e = next;
            else if (e.ValueKind == System.Text.Json.JsonValueKind.Array && int.TryParse(part, out var i) && i >= 0 && i < e.GetArrayLength()) e = e[i];
            else return null;
        }
        return e.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => e.GetString(),
            System.Text.Json.JsonValueKind.Null or System.Text.Json.JsonValueKind.Undefined => null,
            System.Text.Json.JsonValueKind.Object or System.Text.Json.JsonValueKind.Array => e.GetRawText(),
            _ => e.GetRawText(),
        };
    }

    /// <summary>The payload's fields as dotted paths with their values (to the depth a person picks one from), for the builder's sample.</summary>
    public static List<(string Path, string Value)> Fields(System.Text.Json.JsonElement e, string prefix = "", int depth = 0)
    {
        var list = new List<(string, string)>();
        if (e.ValueKind != System.Text.Json.JsonValueKind.Object || depth > 4) return list;
        foreach (var p in e.EnumerateObject())
        {
            var path = prefix + p.Name;
            if (p.Value.ValueKind == System.Text.Json.JsonValueKind.Object) list.AddRange(Fields(p.Value, path + ".", depth + 1));
            else list.Add((path, Value(e, p.Name) ?? "null"));
        }
        return list;
    }
}

/// <summary>"person" (<see cref="PersonId"/>) or "leads".</summary>
public sealed record WhoAnswers(string Kind, long? PersonId);
