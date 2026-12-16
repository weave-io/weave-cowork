using System.Globalization;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>One dated statement a card says, as a draft gives it: its text, the day it holds from (yyyy-mm-dd) if the draft said, and the posts
/// it came from.</summary>
public sealed record FactDraft(string Text, string? HoldsFrom, IReadOnlyList<long> Posts);

/// <summary>What an agent files about its own thread as it resolves it: a few topics and the facts in it.</summary>
public sealed record CardDraft(IReadOnlyList<string> Topics, IReadOnlyList<FactDraft> Facts)
{
    /// <summary>The card a tool call gave (<c>{ topics: [..], facts: [{ text, holdsFrom?, posts? }] }</c>), or null when it gave none. Facts given
    /// as plain strings are facts without a date or posts.</summary>
    public static CardDraft? From(JsonNode? card)
    {
        if (card is not JsonObject o) return null;
        var topics = (o["topics"] as JsonArray ?? []).Select(t => t is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToList();
        var facts = new List<FactDraft>();
        foreach (var f in o["facts"] as JsonArray ?? [])
        {
            if (f is JsonValue v && v.TryGetValue<string>(out var plain)) { facts.Add(new FactDraft(plain, null, [])); continue; }
            if (f is not JsonObject fo) continue;
            var posts = (fo["posts"] as JsonArray ?? []).Select(p => p is JsonValue pv && pv.TryGetValue<long>(out var id) ? id : 0).Where(id => id > 0).ToList();
            facts.Add(new FactDraft((string?)fo["text"] ?? "", (string?)fo["holdsFrom"], posts));
        }
        return new CardDraft(topics, facts);
    }
}

/// <summary>Draft card: <paramref name="AgentId"/> files <paramref name="Card"/> about thread <paramref name="ThreadId"/> as it resolves it.
/// <paramref name="Behalf"/> and <paramref name="Turn"/> are the turn's, as the outcome's are.</summary>
public sealed record DraftCard(long ThreadId, long AgentId, CardDraft Card, long? Behalf = null, string? Turn = null, long? Causation = null);

/// <summary>What Draft card decided: its events and the card's id, or why it was refused; <paramref name="Notes"/> says what of the draft was
/// left out (a date that isn't one, posts from outside the thread).</summary>
public sealed record CardDecision(IReadOnlyList<NewEvent> Events, string? CardId, string? Project, string? Refused, IReadOnlyList<string> Notes);

/// <summary>
/// Library's command for cards from agents' own threads (docs/build/library.md, slice 3; ideas/library-catalogue, "An agent drafts its own
/// thread's card"): Draft card, decided by Library on its own, beside Conversation's outcome, so a refused draft never stops a thread resolving.
/// Accepted only from an agent that takes part in the thread, in a project whose library is on. <c>CardDrafted</c> and one <c>FactRecorded</c>
/// per fact, in <c>library-{project}</c>. A draft doesn't say what it replaces: the librarian links that when it confirms (slice 4).
/// </summary>
public static class Cards
{
    public const int MaxTopics = 5, MaxTopicLength = 60, MaxFacts = 20, MaxFactLength = 500;

    public static string NewCardId() => "card-" + Guid.NewGuid().ToString("N")[..10];
    public static string NewFactId() => "fact-" + Guid.NewGuid().ToString("N")[..10];

    /// <summary>A topic's name as the catalogue keeps it: trimmed, its spaces collapsed, at most <see cref="MaxTopicLength"/> characters.</summary>
    public static string TopicName(string name)
    {
        var s = string.Join(' ', name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length > MaxTopicLength ? s[..MaxTopicLength].TrimEnd() : s;
    }

    /// <summary>How topics are compared: without case.</summary>
    public static string TopicKey(string name) => TopicName(name).ToLowerInvariant();

    public static CardDecision Decide(IDecisionContext d, DraftCard draft)
    {
        var t = draft.ThreadId;
        // the thread, its channel and its project: Conversation's tables (crossings.c4)
        var where = d.Query<(long ChannelId, long? ProjectId, string? Project)>(@"SELECT t.channel_id, ch.project_id, p.name FROM threads t
            JOIN channels ch ON ch.id = t.channel_id LEFT JOIN projects p ON p.id = ch.project_id WHERE t.root_id=@t", new { t }).FirstOrDefault();
        if (where.ChannelId == 0) return Refuse($"There's no thread {t}.");
        if (d.Scalar<int>("SELECT COUNT(*) FROM thread_agents WHERE thread_id=@t AND agent_id=@a", new { t, a = draft.AgentId }) == 0)
            return Refuse($"Only an agent that takes part in thread {t} drafts its card.");
        if (where.ProjectId is not { } projectId) return Refuse("This thread's channel isn't in a project, so there's no library to file a card in.");
        var project = where.Project ?? "The project";
        if (d.Scalar<int>("SELECT COUNT(*) FROM libraries WHERE project_id=@projectId AND is_on=1", new { projectId }) == 0)
            return Refuse($"{project}'s library is off, so no card was drafted.", project);

        var notes = new List<string>();
        var topics = CleanTopics(draft.Card.Topics, notes);
        if (topics.Count == 0) return Refuse("A card needs at least one topic.", project);

        var ours = PostsOf(d, t, draft.Card.Facts.SelectMany(f => f.Posts), notes);
        var facts = draft.Card.Facts.Select(f => CleanFact(f, ours, notes)).OfType<FactDraft>().ToList();
        if (facts.Count > MaxFacts) { notes.Add($"A card has at most {MaxFacts} facts: the last {facts.Count - MaxFacts} were left out."); facts = facts.Take(MaxFacts).ToList(); }
        if (facts.Count == 0) return Refuse("A card needs at least one fact.", project);

        var stream = Libraries.Stream(projectId);
        var cardId = NewCardId();
        var events = new List<NewEvent>
        {
            new(stream, "CardDrafted", new { cardId, projectId, source = new { kind = "thread", threadId = t, channelId = where.ChannelId }, topics, agentId = draft.AgentId },
                draft.AgentId, draft.Behalf, draft.Turn, draft.Causation),
        };
        events.AddRange(facts.Select(f => new NewEvent(stream, "FactRecorded", new { factId = NewFactId(), cardId, projectId, text = f.Text, holdsFrom = f.HoldsFrom, posts = f.Posts },
            draft.AgentId, draft.Behalf, draft.Turn, CausedByIndex: 0)));
        return new CardDecision(events, cardId, project, null, notes);

        CardDecision Refuse(string why, string? p = null) => new([], null, p, why, []);
    }

    /// <summary>A card's topics as given: trimmed, without repeats (compared without case), at most <see cref="MaxTopics"/>; what was left out goes in <paramref name="notes"/>.</summary>
    internal static List<string> CleanTopics(IEnumerable<string> given, List<string> notes)
    {
        var topics = given.Select(TopicName).Where(s => s.Length > 0).DistinctBy(s => s.ToLowerInvariant()).ToList();
        if (topics.Count > MaxTopics) { notes.Add($"A card has at most {MaxTopics} topics: {string.Join(", ", topics.Skip(MaxTopics))} left out."); topics = topics.Take(MaxTopics).ToList(); }
        return topics;
    }

    /// <summary>Of the posts <paramref name="asked"/>, those that are thread <paramref name="thread"/>'s own (its opening post and its replies): the
    /// only posts a fact may cite. The others are named in <paramref name="notes"/>.</summary>
    internal static HashSet<long> PostsOf(IDecisionContext d, long thread, IEnumerable<long> asked, List<string> notes)
    {
        var list = asked.Distinct().ToList();
        // and not one that was deleted or redacted (slice 6)
        var found = list.Count == 0 ? []
            : d.Query<(long Id, bool Gone)>("SELECT id, deleted=1 OR body=@redacted FROM posts WHERE id IN @list AND (id=@thread OR thread_id=@thread)", new { list, thread, redacted = Redaction.Text }).ToList();
        var ours = found.Where(p => !p.Gone).Select(p => p.Id).ToHashSet();
        var outside = list.Where(p => !found.Any(f => f.Id == p)).ToList();
        if (outside.Count > 0) notes.Add($"Posts {string.Join(", ", outside)} aren't in thread {thread}, so no fact cites them.");
        var gone = found.Where(p => p.Gone).Select(p => p.Id).ToList();
        if (gone.Count > 0) notes.Add($"Posts {string.Join(", ", gone)} were deleted or redacted, so no fact cites them.");
        return ours;
    }

    /// <summary>A fact as the catalogue keeps it: its spaces collapsed, at most <see cref="MaxFactLength"/> characters, a day or none, only
    /// <paramref name="ours"/> as its posts; null when it says nothing.</summary>
    internal static FactDraft? CleanFact(FactDraft f, HashSet<long> ours, List<string> notes)
    {
        var text = string.Join(' ', f.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0) return null;
        if (text.Length > MaxFactLength) text = text[..MaxFactLength].TrimEnd() + "…";
        var from = Day(f.HoldsFrom);
        if (f.HoldsFrom is { Length: > 0 } given && from is null) notes.Add($"\"{given}\" isn't a date (yyyy-mm-dd), so \"{Short(text)}\" has none.");
        return new FactDraft(text, from, f.Posts.Where(ours.Contains).Distinct().ToList());
    }

    /// <summary>yyyy-mm-dd, from a date or a date and time; null when it isn't one.</summary>
    public static string? Day(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) && s.Length >= 10 && s[4] == '-'
            ? DateOnly.FromDateTime(at.UtcDateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }

    static string Short(string s) => s.Length > 40 ? s[..40].TrimEnd() + "…" : s;
}
