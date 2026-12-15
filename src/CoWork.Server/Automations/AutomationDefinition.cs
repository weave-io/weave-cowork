using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoWork.Server;

/// <summary>What a lead enters in the builder: the automation's name, its trigger (when, and its conditions: if), its steps (then) and who
/// answers for its runs. Saved as a new version each time.</summary>
public record AutomationBody(string? Name, TriggerBody? Trigger, StepBody[]? Steps, WhoAnswersBody? WhoAnswers);

/// <summary>When: "a post in a channel of the project" (kind "post"), optionally by a given author, whose text contains some words, that isn't a
/// reply in a thread.</summary>
public record TriggerBody(string? Kind, long? ChannelId, AuthorBody? Author, string? Contains, bool? NotAReply);

/// <summary>Who wrote the post: anyone, a person (by id) or a service (by id).</summary>
public record AuthorBody(string? Kind, long? Id);

/// <summary>Then: one command the run sends. "giveWork": give the trigger post's work to an agent, with an instruction.</summary>
public record StepBody(string? Kind, long? AgentId, string? Instruction);

/// <summary>Who answers its agents' asks: a named person ("person"), or the project's leads ("leads").</summary>
public record WhoAnswersBody(string? Kind, long? PersonId);

/// <summary>One version of an automation, as stored in AutomationSaved and read back from <c>automations.definition</c>.</summary>
public sealed record AutomationDefinition(Trigger Trigger, Step[] Steps, WhoAnswers WhoAnswers)
{
    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static AutomationDefinition Parse(string json) => JsonSerializer.Deserialize<AutomationDefinition>(json, Json)!;
    public static AutomationDefinition From(JsonElement e) => e.Deserialize<AutomationDefinition>(Json)!;
}

/// <summary>A post in <see cref="ChannelId"/>; <see cref="Author"/> "anyone", "person" or "service" (then <see cref="AuthorId"/>);
/// <see cref="Contains"/> words its text must contain (any case), or null; <see cref="NotAReply"/>: only posts that start a conversation.</summary>
public sealed record Trigger(string Kind, long ChannelId, string Author, long? AuthorId, string? Contains, bool NotAReply)
{
    /// <summary>Whether a post matches the trigger and its conditions. A post caused by a run (one an automation posted, or one a run's step
    /// made) never does: the loop guard, whatever the automation says.</summary>
    public bool Matches(long channelId, long? threadId, string body, long? authorId, string? authorKind, bool causedByARun)
    {
        if (causedByARun || authorKind == "automation") return false;
        if (channelId != ChannelId) return false;
        if (NotAReply && threadId is not null) return false;
        if (Author != "anyone" && (authorId != AuthorId || authorKind != Author)) return false;
        return string.IsNullOrEmpty(Contains) || body.Contains(Contains, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>A step: "giveWork" to <see cref="AgentId"/> with <see cref="Instruction"/>.</summary>
public sealed record Step(string Kind, long? AgentId, string? Instruction);

/// <summary>"person" (<see cref="PersonId"/>) or "leads".</summary>
public sealed record WhoAnswers(string Kind, long? PersonId);
