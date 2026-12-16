namespace CoWork.Server;

/// <summary>A fact the librarian files: what a draft's fact says, and the facts already in the catalogue it replaces (their ids).</summary>
public sealed record FactToFile(FactDraft Fact, IReadOnlyList<string> Replaces);

/// <summary>One link the librarian makes as it confirms a draft: the draft's fact <paramref name="Fact"/> replaces <paramref name="Replaces"/>.</summary>
public sealed record Replacement(string Fact, string Replaces);

/// <summary>The role holder's turn, as Library's commands record it: who, in which thread (what it files from follows from it:
/// <see cref="Filing.Channels(IDecisionContext, Librarian)"/>), and for whom and in which turn; in a filing round's thread, the round's
/// <paramref name="Scope"/>, outside which it files nothing.</summary>
public sealed record Librarian(long AgentId, long ThreadId, long? Behalf = null, string? Turn = null, RoundScope? Scope = null);

/// <summary>What a command of the librarian's decided: its events, or why it was refused; <paramref name="Project"/> is the project's name,
/// <paramref name="CardId"/> the card it filed or confirmed, <paramref name="NewTopics"/> the topics it added to the project, and
/// <paramref name="Notes"/> what of the request was left out.</summary>
public sealed record FilingDecision(IReadOnlyList<NewEvent> Events, string? Refused, string? Project = null, string? CardId = null,
    IReadOnlyList<string>? NewTopics = null, IReadOnlyList<string>? Notes = null)
{
    public static FilingDecision Refuse(string why, string? project = null) => new([], why, project);
}

/// <summary>
/// The librarian's commands for cards (docs/build/library.md, slices 4 and 5; ideas/library-catalogue, "The librarian is a role"): File card,
/// Confirm card and Skip source, decided in Library against Project libraries: the caller holds the librarian role in the project, whose library is
/// on. The source or draft is in the project's filing queue (<see cref="FilingQueue"/>), in a channel the holder files from in its thread
/// (<see cref="Channels(IDecisionContext, long, long, RoundScope?)"/>, the same rule the queue is read with).
/// Events in <c>library-{project}</c>: CardFiled, CardConfirmed, FactRecorded (as Draft card's), FactReplaced, SourceSkipped, and TopicAdded for a
/// topic the project didn't have.
/// </summary>
public static class Filing
{
    public const int MaxWhy = 300;

    /// <summary>Why <paramref name="agentId"/> may not keep project <paramref name="projectId"/>'s library, or null when it holds the role there and
    /// the library is on. Names the holder by display name: an agent that copies it doesn't mention anyone.</summary>
    public static string? NotTheLibrarian(IDecisionContext d, long projectId, long agentId, out string project)
    {
        project = d.Scalar<string?>("SELECT name FROM projects WHERE id=@projectId", new { projectId }) ?? "The project";       // Projects' table (crossings.c4)
        var library = d.Query<LibraryRow>("SELECT * FROM libraries WHERE project_id=@projectId", new { projectId }).FirstOrDefault();
        if (library is not { IsOn: true }) return $"{project}'s library is off, so nothing new is filed.";
        if (library.HolderId == agentId) return null;
        if (library.HolderId is not { } holder) return $"Only the librarian keeps {project}'s library, and nobody holds the role now: a lead gives it in Project settings › Library.";
        var name = d.Scalar<string?>("SELECT display_name FROM members WHERE id=@holder", new { holder }) ?? "another agent";
        return $"Only the librarian keeps {project}'s library: {name} holds the role there.";
    }

    /// <summary>
    /// The channels the librarian files from in <paramref name="threadId"/>, the one rule for its filing queue (<see cref="FilingTools.Visibility"/>)
    /// and its commands (File card, Confirm card, Skip source and the facts they replace): what it may read there (<see cref="AgentReads"/>: what
    /// everyone who can talk to it or read it there may see), and in a filing round's thread (<paramref name="round"/>) only the round's audience
    /// within that.
    /// </summary>
    public static IReadOnlySet<long> Channels(IDecisionContext d, long threadId, long agentId, RoundScope? round)
    {
        var reads = AgentReads.Channels(d, threadId, agentId);
        if (round is null || reads.Count == 0) return reads;
        return d.Query<long>($"SELECT ch.id FROM channels ch WHERE ch.id IN @reads AND {round.Sql}", new { reads = reads.ToArray() }).ToHashSet();
    }

    public static IReadOnlySet<long> Channels(IDecisionContext d, Librarian who) => Channels(d, who.ThreadId, who.AgentId, who.Scope);

    /// <summary>Why <paramref name="who"/> may not file <paramref name="what"/> from <paramref name="channelId"/>, or null when it may. Outside what
    /// it may read here, the same answer whether the source exists or not.</summary>
    static string? NotFiledHere(IDecisionContext d, Librarian who, long channelId, string what)
    {
        if (Channels(d, who).Contains(channelId)) return null;
        return who.Scope is not null && AgentReads.Channels(d, who.ThreadId, who.AgentId).Contains(channelId) ? OutsideTheRound(what) : Unavailable(what);
    }

    static string Unavailable(string what) => $"{what} isn't available here: you file only what everyone who can talk to you or read you in this thread may see.";

    /// <summary>The source as the queue holds it, in any project (a channel is in one project).</summary>
    static QueuedSource? Queued(IDecisionContext d, string kind, long refId, int version) =>
        d.Query<QueuedSource>(@"SELECT project_id, kind, ref_id, version, channel_id, thread_id, title, name, how, finished_by, finished_at, card_id, drafted_by, state
            FROM filing_queue WHERE kind=@kind AND ref_id=@refId AND version=@version ORDER BY position DESC LIMIT 1", new { kind, refId, version }).FirstOrDefault();

    static QueuedSource? Drafted(IDecisionContext d, string cardId) =>
        d.Query<QueuedSource>(@"SELECT project_id, kind, ref_id, version, channel_id, thread_id, title, name, how, finished_by, finished_at, card_id, drafted_by, state
            FROM filing_queue WHERE card_id=@cardId", new { cardId }).FirstOrDefault();

    /// <summary>How a source is named in an event: as CardDrafted's (kind, threadId, channelId), and a document's canvas or an artifact with its
    /// version and title; <c>at</c>, when it finished.</summary>
    public static object SourceData(QueuedSource q) => q.Kind switch
    {
        "document" => new { kind = q.Kind, canvasId = q.RefId, version = q.Version, threadId = q.ThreadId, channelId = q.ChannelId, title = q.Title, name = q.Name, at = q.FinishedAt },
        "artifact" => new { kind = q.Kind, artifactId = q.RefId, version = q.Version, threadId = q.ThreadId, channelId = q.ChannelId, title = q.Title, at = q.FinishedAt },
        _ => (object)new { kind = q.Kind, threadId = q.RefId, channelId = q.ChannelId, title = q.Title, at = q.FinishedAt },
    };

    /// <summary>A waiting source <paramref name="who"/> may file, or why not.</summary>
    static (QueuedSource? Source, string? Refused, string? Project) Waiting(IDecisionContext d, Librarian who, string source)
    {
        if (FilingQueue.ParseSource(source) is not { } parsed)
            return (null, $"\"{source}\" isn't a source: name one as the filing queue does, like thread-42, document-7-v4 or artifact-9-v2.", null);
        var q = Queued(d, parsed.Kind, parsed.RefId, parsed.Version);
        if (q is null) return (null, $"{source} isn't in a filing queue: only finished sources (resolved threads, named document versions, artifact versions) wait to be filed.", null);
        if (NotTheLibrarian(d, q.ProjectId, who.AgentId, out var project) is { } not) return (null, not, project);
        if (NotFiledHere(d, who, q.ChannelId, q.Source) is { } elsewhere) return (null, elsewhere, project);
        if (q.State != "waiting") return (null, $"{q.Source} was {q.State} already{(q.CardId is null ? "" : $" ({q.CardId})")}: a source is filed once.", project);
        if (q.CardId is { } draft)
            return (null, $"{q.Source} has a card an agent drafted, {draft}: confirm it with cowork_confirm_card instead.", project);
        return (q, null, project);
    }

    /// <summary>File card: a card for a source waiting in the queue, its topics (mapped onto the project's, compared without case; a new one is
    /// added), its facts (each citing only the posts of the thread the source is in) and which facts already filed each one replaces.</summary>
    public static FilingDecision FileCard(IDecisionContext d, Librarian who, string source, IReadOnlyList<string> topics, IReadOnlyList<FactToFile> facts)
    {
        var (q, refused, project) = Waiting(d, who, source);
        if (q is null) return FilingDecision.Refuse(refused!, project);
        var notes = new List<string>();
        var (names, added) = MapTopics(d, q.ProjectId, Cards.CleanTopics(topics, notes));
        if (names.Count == 0) return FilingDecision.Refuse("A card needs at least one topic.", project);

        var ours = q.ThreadId == 0 ? new HashSet<long>() : Cards.PostsOf(d, q.ThreadId, facts.SelectMany(f => f.Fact.Posts), notes);
        var kept = facts.Select(f => (Fact: Cards.CleanFact(f.Fact, ours, notes), f.Replaces)).Where(f => f.Fact is not null).ToList();
        if (kept.Count > Cards.MaxFacts) { notes.Add($"A card has at most {Cards.MaxFacts} facts: the last {kept.Count - Cards.MaxFacts} were left out."); kept = kept.Take(Cards.MaxFacts).ToList(); }
        if (kept.Count == 0) return FilingDecision.Refuse("A card needs at least one fact.", project);

        var cardId = Cards.NewCardId();
        var factIds = kept.Select(_ => Cards.NewFactId()).ToList();
        var links = kept.SelectMany((f, i) => f.Replaces.Select(old => new Replacement(factIds[i], old.Trim()))).ToList();
        if (Links(d, who, q.ProjectId, cardId, links) is { } bad) return FilingDecision.Refuse(bad, project);

        var stream = Libraries.Stream(q.ProjectId);
        var events = Added(stream, q.ProjectId, who, added);
        var filed = events.Count;
        events.Add(new(stream, "CardFiled", new { cardId, projectId = q.ProjectId, source = SourceData(q), topics = names, agentId = who.AgentId }, who.AgentId, who.Behalf, who.Turn));
        events.AddRange(kept.Select((f, i) => new NewEvent(stream, "FactRecorded",
            new { factId = factIds[i], cardId, projectId = q.ProjectId, text = f.Fact!.Text, holdsFrom = f.Fact.HoldsFrom, posts = f.Fact.Posts }, who.AgentId, who.Behalf, who.Turn, CausedByIndex: filed)));
        events.AddRange(Replaced(stream, q.ProjectId, cardId, who, links, filed));
        return new FilingDecision(events, null, project, cardId, added, notes);
    }

    /// <summary>Confirm card: a draft an agent made as it resolved its thread, which waits in the queue. Its topics are mapped onto the project's
    /// (none given: the draft's own), and each link says which of its facts replaces which fact already filed.</summary>
    public static FilingDecision ConfirmCard(IDecisionContext d, Librarian who, string cardId, IReadOnlyList<string>? topics, IReadOnlyList<Replacement> replaces)
    {
        cardId = cardId.Trim();
        var q = Drafted(d, cardId);
        if (q is null) return FilingDecision.Refuse($"There's no draft {cardId} in a filing queue: only cards agents drafted as they resolved their threads are confirmed.");
        if (NotTheLibrarian(d, q.ProjectId, who.AgentId, out var project) is { } not) return FilingDecision.Refuse(not, project);
        if (NotFiledHere(d, who, q.ChannelId, cardId) is { } elsewhere) return FilingDecision.Refuse(elsewhere, project);
        if (q.State != "waiting") return FilingDecision.Refuse($"{cardId} was {q.State} already.", project);

        var notes = new List<string>();
        var given = topics is { Count: > 0 } ? topics : DraftTopics(d, q.ProjectId, cardId);
        var (names, added) = MapTopics(d, q.ProjectId, Cards.CleanTopics(given, notes));
        if (names.Count == 0) return FilingDecision.Refuse("A card needs at least one topic.", project);

        var links = replaces.Select(r => new Replacement(r.Fact.Trim(), r.Replaces.Trim())).ToList();
        var own = d.Query<string>("SELECT fact_id FROM library_facts WHERE card_id=@cardId", new { cardId }).ToHashSet();
        if (links.FirstOrDefault(l => !own.Contains(l.Fact)) is { } stranger)
            return FilingDecision.Refuse($"{stranger.Fact} isn't one of {cardId}'s facts: it has {string.Join(", ", own.Order())}.", project);
        if (Links(d, who, q.ProjectId, cardId, links) is { } bad) return FilingDecision.Refuse(bad, project);

        var stream = Libraries.Stream(q.ProjectId);
        var events = Added(stream, q.ProjectId, who, added);
        var confirmed = events.Count;
        events.Add(new(stream, "CardConfirmed", new { cardId, projectId = q.ProjectId, topics = names, agentId = who.AgentId }, who.AgentId, who.Behalf, who.Turn));
        events.AddRange(Replaced(stream, q.ProjectId, cardId, who, links, confirmed));
        return new FilingDecision(events, null, project, cardId, added, notes);
    }

    /// <summary>Skip source: the librarian decides a waiting source has nothing lasting to file. A draft isn't skipped: it's a card already.</summary>
    public static FilingDecision SkipSource(IDecisionContext d, Librarian who, string source, string? why)
    {
        var (q, refused, project) = Waiting(d, who, source);
        if (q is null) return FilingDecision.Refuse(refused!, project);
        why = string.Join(' ', (why ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (why.Length > MaxWhy) why = why[..MaxWhy].TrimEnd() + "…";
        return new FilingDecision([new(Libraries.Stream(q.ProjectId), "SourceSkipped", new { projectId = q.ProjectId, source = SourceData(q), why = why.Length == 0 ? null : why, agentId = who.AgentId },
            who.AgentId, who.Behalf, who.Turn)], null, project);
    }

    static string OutsideTheRound(string what) => $"{what} isn't this filing round's: a round files only what waits for its own audience. Another round files it.";

    /// <summary>The topics a draft gave, as the project names them now.</summary>
    static List<string> DraftTopics(IDecisionContext d, long projectId, string cardId)
    {
        var data = d.Scalar<string?>("SELECT data FROM events WHERE stream_id=@stream AND type='CardDrafted' AND json_extract(data,'$.cardId')=@cardId",
            new { stream = Libraries.Stream(projectId), cardId });
        return data is null ? [] : System.Text.Json.JsonDocument.Parse(data).RootElement.GetProperty("topics").EnumerateArray().Select(t => t.GetString() ?? "").ToList();
    }

    /// <summary>Topics as the project names them (compared without case), and those it doesn't have yet, which the card adds.</summary>
    internal static (List<string> Names, List<string> Added) MapTopics(IDecisionContext d, long projectId, IReadOnlyList<string> topics)
    {
        var names = new List<string>(); var added = new List<string>();
        foreach (var t in topics)
        {
            var known = d.Scalar<string?>("SELECT name FROM library_topics WHERE project_id=@projectId AND key=@key", new { projectId, key = Cards.TopicKey(t) });
            names.Add(known ?? t);
            if (known is null) added.Add(t);
        }
        return (names, added);
    }

    static List<NewEvent> Added(string stream, long projectId, Librarian who, IEnumerable<string> added) =>
        added.Select(topic => new NewEvent(stream, "TopicAdded", new { projectId, topic, agentId = who.AgentId }, who.AgentId, who.Behalf, who.Turn)).ToList();

    /// <summary>Why a link can't be made: the fact it replaces isn't the project's, the holder can't see it, it's this card's own, it was replaced
    /// already, or two facts replace it. Null: every link holds.</summary>
    static string? Links(IDecisionContext d, Librarian who, long projectId, string cardId, IReadOnlyList<Replacement> links)
    {
        foreach (var twice in links.GroupBy(l => l.Replaces).Where(g => g.Count() > 1))
            return $"{twice.Key} is replaced by one fact, not {twice.Count()}: give the link once.";
        if (links.Count == 0) return null;
        var files = Channels(d, who);
        foreach (var l in links)
        {
            // Card sources' facts still on a card that isn't withdrawn
            var old = d.Query<(string Id, long ProjectId, string CardId, long ChannelId, string? ReplacedBy)>(@"SELECT f.fact_id, c.project_id, f.card_id, c.channel_id, f.replaced_by
                FROM library_facts f JOIN library_cards c ON c.card_id = f.card_id WHERE f.fact_id=@id AND c.withdrawn=0", new { id = l.Replaces }).FirstOrDefault();
            if (old.Id is null || old.ProjectId != projectId || !files.Contains(old.ChannelId))
                return $"There's no fact {l.Replaces} in this library that you may see: search the catalogue (cowork_catalogue_search, cowork_topic_facts) for the fact's id.";
            if (old.CardId == cardId) return $"{l.Replaces} is on this card: a fact replaces one filed before it.";
            if (old.ReplacedBy is { } by) return $"{l.Replaces} was replaced already, by {by}: if this fact replaces that one, link it to {by}.";
        }
        return null;
    }

    static IEnumerable<NewEvent> Replaced(string stream, long projectId, string cardId, Librarian who, IEnumerable<Replacement> links, int causedBy) =>
        links.Select(l => new NewEvent(stream, "FactReplaced", new { projectId, factId = l.Fact, replaces = l.Replaces, cardId, agentId = who.AgentId },
            who.AgentId, who.Behalf, who.Turn, CausedByIndex: causedBy));
}
