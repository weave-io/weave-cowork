using Dapper;

namespace CoWork.Server;

/// <summary>
/// Withdraw card (docs/build/library.md, slice 6): a card one of whose sources went away is withdrawn, decided from Card sources. Nobody asks for
/// it but Withdraw on removal. <c>CardWithdrawn</c> in <c>library-{project}</c> says which card, why, the post that went away (when one did), the
/// card's source (so it can be filed again), <c>removedFacts</c>: the facts that came only from what went away, which a refiled card leaves out, and
/// <c>sourceGone</c>: the source itself went away (its channel deleted, a thread's opening post removed, an artifact version redacted), so it isn't
/// filed again.
/// </summary>
public static class Withdrawals
{
    sealed class Due
    {
        public string CardId { get; set; } = ""; public long ProjectId { get; set; } public string SourceKind { get; set; } = ""; public long ThreadId { get; set; }
        public long ChannelId { get; set; } public string? Why { get; set; } public long? Post { get; set; } public long? Position { get; set; }
    }

    public static IReadOnlyList<NewEvent> Withdraw(IDecisionContext d, string cardId)
    {
        var card = d.Query<Due>(@"SELECT card_id AS CardId, project_id AS ProjectId, source_kind AS SourceKind, thread_id AS ThreadId, channel_id AS ChannelId, due AS Why,
            due_post AS Post, due_position AS Position FROM library_cards WHERE card_id=@cardId AND withdrawn=0 AND due IS NOT NULL", new { cardId }).FirstOrDefault();
        if (card is null) return [];          // withdrawn already, or nothing went away
        // what came only from what went away: with a post, the facts that cite it and nothing else; with the whole thread or channel, every fact
        var removedFacts = card.Post is { } post && post != card.ThreadId
            ? d.Query<string>(@"SELECT fp.fact_id FROM library_fact_posts fp WHERE fp.post_id=@post AND fp.card_id=@cardId
                AND NOT EXISTS (SELECT 1 FROM library_fact_posts o WHERE o.fact_id=fp.fact_id AND o.post_id<>@post) ORDER BY fp.fact_id", new { post, cardId })
            : d.Query<string>("SELECT fact_id FROM library_facts WHERE card_id=@cardId ORDER BY fact_id", new { cardId });
        // the source itself went away (its channel, a thread's opening post, the artifact version): there's nothing left to file again
        var sourceGone = card.Why is "channel deleted" or "artifact redacted" || card.SourceKind == "thread" && card.Post == card.ThreadId;
        return [new NewEvent(Libraries.Stream(card.ProjectId), "CardWithdrawn", new
        {
            cardId, projectId = card.ProjectId, why = card.Why, postId = card.Post,
            source = new { kind = card.SourceKind, threadId = card.ThreadId, channelId = card.ChannelId }, removedFacts, sourceGone,
        }, Causation: card.Position)];
    }
}

/// <summary>
/// Withdraw on removal (Library's automation; docs/build/library.md, slice 6): whenever a source of a card goes away (a post a fact cites, or the
/// source thread's opening post, redacted or deleted; the artifact version a card was filed about, redacted; the source's channel deleted), Withdraw
/// card, at once. Its to-do is Card sources' cards with a
/// withdrawal due, filled in the commit that removed the source; it wakes on that commit, and every few seconds besides, so a restart or a missed
/// wake loses nothing. It runs whether the project's library is on or off. The filing queue puts a withdrawn card's source back, unless it's gone.
/// </summary>
public sealed class WithdrawOnRemoval(Db db, IEventStore store, ILogger<WithdrawOnRemoval> log) : BackgroundService
{
    public static TimeSpan Every = TimeSpan.FromSeconds(5);
    static readonly HashSet<string> Wakers = ["MessageRedacted", "MessageDeleted", "ChannelDeleted", "ArtifactRedacted"];
    readonly SemaphoreSlim _wake = new(0);

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var _ = store.Subscribe(batch => { if (batch.Any(e => Wakers.Contains(e.Type))) try { _wake.Release(); } catch (SemaphoreFullException) { } });
        await Task.Yield();
        while (!ct.IsCancellationRequested)
        {
            try { WithdrawWhatIsDue(); }
            catch (Exception e) { log.LogWarning(e, "withdraw on removal couldn't run"); }
            try { await _wake.WaitAsync(Every, ct); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>Withdraws every card whose withdrawal is due, one command each. Returns how many it withdrew.</summary>
    public int WithdrawWhatIsDue()
    {
        List<string> due;
        using (var c = db.Open()) due = c.Query<string>("SELECT card_id FROM library_cards WHERE due IS NOT NULL AND withdrawn=0 ORDER BY due_position, card_id").ToList();
        return due.Sum(card => store.Append(d => Withdrawals.Withdraw(d, card)).Count);
    }
}
