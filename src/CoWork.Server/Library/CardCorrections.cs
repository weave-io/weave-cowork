using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>One fact's correction: new words (null: keep them), a new day it holds from (<paramref name="SetHoldsFrom"/>; null clears it), or
/// taking it off the card.</summary>
public sealed record FactCorrection(string FactId, string? Text = null, bool SetHoldsFrom = false, string? HoldsFrom = null, bool Remove = false);

/// <summary>What a person corrects on a card: some of its facts, and topics to take off it.</summary>
public sealed record CardCorrection(IReadOnlyList<FactCorrection> Facts, IReadOnlyList<string> RemoveTopics);

/// <summary>What Correct card decided: its events, or why it was refused and the HTTP status that says so.</summary>
public sealed record CorrectionDecision(IReadOnlyList<NewEvent> Events, string? Refused = null, int Status = 200);

/// <summary>
/// Correct card (docs/build/library.md, slice 6; ideas/library-catalogue: "a person corrects a card whose sources they can all see"): a person
/// who sees every one of a card's sources changes a fact's words or date, or takes a fact or a topic off it. People only: an agent suggests, it
/// never corrects. A card keeps at least one fact and one topic; a card whose source went away can't be corrected. <c>CardCorrected</c> (what
/// changed, by whom) in <c>library-{project}</c>. The librarian isn't told: it reads corrections in the catalogue.
/// </summary>
public static class CardCorrections
{
    public static CorrectionDecision Decide(IDecisionContext d, long projectId, string cardId, long by, CardCorrection change)
    {
        var card = d.Query<(long ChannelId, string Topics, int Withdrawn, string? Due)>(
            "SELECT channel_id, topics, withdrawn, due FROM library_cards WHERE card_id=@cardId AND project_id=@projectId", new { cardId, projectId }).ToList();
        if (card.Count == 0) return Refuse(404, "No such card.");
        var (channelId, topicsJson, withdrawn, due) = card[0];
        if (withdrawn == 1 || due is not null) return Refuse(409, "This card was withdrawn: one of its sources went away.");
        if (d.Scalar<int>("SELECT COUNT(*) FROM members m JOIN people p ON p.member_id=m.id WHERE m.id=@by AND m.removed=0", new { by }) == 0)
            return Refuse(403, "Only people correct cards. An agent can say what's wrong in the card's thread.");
        // the all-sources rule, as the catalogue applies it (Access.SeesChannel; crossings.c4)
        var sources = new[] { channelId };
        var seen = d.Scalar<int>($"SELECT COUNT(*) FROM channels ch WHERE ch.id IN @sources AND {Access.SeesChannel}", new { sources, m = by });
        if (seen < sources.Length) return Refuse(403, "Only someone who sees every source of a card corrects it.");

        if (change.Facts.Count == 0 && change.RemoveTopics.Count == 0) return Refuse(400, "Say what to correct.");
        var onCard = d.Query<string>("SELECT fact_id FROM library_facts WHERE card_id=@cardId", new { cardId }).ToHashSet();
        var facts = new JsonArray();
        foreach (var f in change.Facts.DistinctBy(f => f.FactId))
        {
            if (!onCard.Contains(f.FactId)) return Refuse(400, $"{f.FactId} isn't on this card.");
            var o = new JsonObject { ["factId"] = f.FactId };
            if (f.Remove) o["removed"] = true;
            else
            {
                if (f.Text is { } given)
                {
                    var text = string.Join(' ', given.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    if (text.Length == 0) return Refuse(400, "A fact needs words. To take it off the card, remove it.");
                    o["text"] = text.Length > Cards.MaxFactLength ? text[..Cards.MaxFactLength].TrimEnd() + "…" : text;
                }
                if (f.SetHoldsFrom)
                {
                    var day = Cards.Day(f.HoldsFrom);
                    if (f.HoldsFrom is { Length: > 0 } && day is null) return Refuse(400, $"\"{f.HoldsFrom}\" isn't a date (yyyy-mm-dd).");
                    o["holdsFrom"] = day;
                }
                if (o.Count == 1) continue;           // nothing about it changes
            }
            facts.Add(o);
        }
        if (onCard.Count - change.Facts.Where(f => f.Remove).Select(f => f.FactId).Distinct().Count() < 1) return Refuse(400, "A card keeps at least one fact.");

        var topics = System.Text.Json.JsonSerializer.Deserialize<List<string>>(topicsJson) ?? [];
        var removeTopics = new JsonArray();
        foreach (var key in change.RemoveTopics.Select(Cards.TopicKey).Distinct())
        {
            if (topics.FirstOrDefault(t => Cards.TopicKey(t) == key) is not { } name) return Refuse(400, $"This card isn't under the topic \"{key}\".");
            removeTopics.Add(name);
        }
        if (topics.Count - removeTopics.Count < 1) return Refuse(400, "A card keeps at least one topic.");
        if (facts.Count == 0 && removeTopics.Count == 0) return new([]);

        return new([new NewEvent(Libraries.Stream(projectId), "CardCorrected", new JsonObject
        {
            ["cardId"] = cardId, ["projectId"] = projectId, ["facts"] = facts, ["topicsRemoved"] = removeTopics,
        }, by)]);

        static CorrectionDecision Refuse(int status, string why) => new([], why, status);
    }
}
