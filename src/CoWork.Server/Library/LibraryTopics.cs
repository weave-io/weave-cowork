namespace CoWork.Server;

/// <summary>
/// The librarian's commands for a project's topics (docs/build/library.md, slices 4 and 5): Add topic, Rename topic and Merge topics, decided in
/// Library against Project libraries (the caller holds the role, the library is on) and the project's topics (<c>library_topics</c>, compared
/// without case). TopicAdded, TopicRenamed and TopicsMerged in <c>library-{project}</c>; the catalogue moves the cards, and leads see each change.
/// </summary>
public static class LibraryTopics
{
    static string? Known(IDecisionContext d, long projectId, string name) =>
        d.Scalar<string?>("SELECT name FROM library_topics WHERE project_id=@projectId AND key=@key", new { projectId, key = Cards.TopicKey(name) });

    static NewEvent Event(long projectId, Librarian who, string type, object data) => new(Libraries.Stream(projectId), type, data, who.AgentId, who.Behalf, who.Turn);

    public static FilingDecision Add(IDecisionContext d, Librarian who, long projectId, string topic)
    {
        if (Filing.NotTheLibrarian(d, projectId, who.AgentId, out var project) is { } not) return FilingDecision.Refuse(not, project);
        var name = Cards.TopicName(topic);
        if (name.Length == 0) return FilingDecision.Refuse("Name the topic.", project);
        if (Known(d, projectId, name) is { } known) return FilingDecision.Refuse($"{project} has the topic {known} already.", project);
        return new([Event(projectId, who, "TopicAdded", new { projectId, topic = name, agentId = who.AgentId })], null, project, NewTopics: [name]);
    }

    public static FilingDecision Rename(IDecisionContext d, Librarian who, long projectId, string topic, string to)
    {
        if (Filing.NotTheLibrarian(d, projectId, who.AgentId, out var project) is { } not) return FilingDecision.Refuse(not, project);
        if (Known(d, projectId, topic) is not { } old) return FilingDecision.Refuse($"{project} has no topic {Cards.TopicName(topic)}.", project);
        var name = Cards.TopicName(to);
        if (name.Length == 0) return FilingDecision.Refuse("Say what to rename it to.", project);
        if (name == old) return FilingDecision.Refuse($"{old} is called that already.", project);
        if (Cards.TopicKey(name) != Cards.TopicKey(old) && Known(d, projectId, name) is { } other)
            return FilingDecision.Refuse($"{project} has the topic {other} already: merge {old} into it instead.", project);
        return new([Event(projectId, who, "TopicRenamed", new { projectId, topic = old, to = name, agentId = who.AgentId })], null, project);
    }

    public static FilingDecision Merge(IDecisionContext d, Librarian who, long projectId, IReadOnlyList<string> topics, string into)
    {
        if (Filing.NotTheLibrarian(d, projectId, who.AgentId, out var project) is { } not) return FilingDecision.Refuse(not, project);
        var target = Cards.TopicName(into);
        if (target.Length == 0) return FilingDecision.Refuse("Say which topic to merge them into.", project);
        target = Known(d, projectId, target) ?? target;
        var merged = new List<string>();
        foreach (var t in topics.Select(Cards.TopicName).Where(t => t.Length > 0 && Cards.TopicKey(t) != Cards.TopicKey(target)).DistinctBy(Cards.TopicKey))
        {
            if (Known(d, projectId, t) is not { } name) return FilingDecision.Refuse($"{project} has no topic {t}.", project);
            merged.Add(name);
        }
        if (merged.Count == 0) return FilingDecision.Refuse($"Name the topics to merge into {target}, other than {target} itself.", project);
        return new([Event(projectId, who, "TopicsMerged", new { projectId, topics = merged, into = target, agentId = who.AgentId })], null, project);
    }
}
