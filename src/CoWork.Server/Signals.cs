using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// Signals (Agents; everyday conversation, slice 2): a reaction an agent acts on. A ✅ on an agent's post in a thread, from whoever answers for
/// the agent or whoever started the thread, resolves the thread with that post as its outcome; taking the ✅ away opens it again. A 🛑 from
/// whoever answers for the agent stops its turn there. Anyone else's ✅ or 🛑 is only a reaction. (👀, an agent's "I took it", is added where
/// a mention gives it the work: Dispatcher.Post.) Drawn as an automation that reads the reaction; it runs in the reaction's own transaction.
/// </summary>
public static class Signals
{
    public const string Resolve = "✅", Stop = "🛑";

    /// <summary>A turn to stop once the reaction is recorded: the runner is told, and its open asks in the thread are answered "cancelled".</summary>
    public sealed record StopRequest(long AgentId, long ThreadId, IReadOnlyList<string> RequestIds);

    /// <summary>What a reaction (added or taken away) on <paramref name="post"/> by <paramref name="me"/> also does, decided on the state of the
    /// transaction: events to append with it, and a turn to stop afterwards.</summary>
    public static (List<NewEvent> Events, StopRequest? Stop) On(IDecisionContext ctx, PostRow post, long me, string emoji, bool added)
    {
        var none = (new List<NewEvent>(), (StopRequest?)null);
        if (emoji is not (Resolve or Stop) || post.ThreadId is not { } t || post.Kind != "text") return none;
        if (ThreadCommands.IsArchived(ctx, t)) return none;          // an archived thread never changes again: a ✅ or 🛑 there is only a reaction
        var agent = ctx.Query<(long Id, long? Owner)>("SELECT m.id, a.owner_id FROM members m JOIN agents a ON a.member_id=m.id WHERE m.id=@id AND m.kind='agent'", new { id = post.AuthorId }).FirstOrDefault();
        if (agent.Id == 0) return none;
        var (answerer, leads) = Dispatcher.Answerers(ctx, agent.Id, t, agent.Owner ?? 0);
        var answers = me == answerer || leads.Contains(me);
        var startedBy = ctx.Scalar<long?>("SELECT started_by FROM threads WHERE root_id=@t", new { t });
        var resolvedPost = ctx.Scalar<long?>("SELECT resolved_post FROM threads WHERE root_id=@t", new { t });

        if (emoji == Resolve && added && (answers || me == startedBy) && resolvedPost is null)
        {
            var title = ctx.Scalar<string?>("SELECT title FROM threads WHERE root_id=@t", new { t })
                ?? FirstLine(ctx.Scalar<string?>("SELECT body FROM posts WHERE id=@t", new { t }) ?? "");
            var summary = post.Body.Length > 4000 ? post.Body[..4000] + "…" : post.Body;
            var (resolved, _) = Outcomes.Resolved(ctx, t, agent.Id, title, summary, me, me, null, new { emoji, by = me, postId = post.Id });
            return ([resolved], null);
        }
        if (emoji == Resolve && !added && resolvedPost is { } outcome)
        {
            // only the ✅ that resolved it opens it again, when the same person takes it away
            var meta = ctx.Scalar<string?>("SELECT meta FROM posts WHERE id=@outcome", new { outcome });
            var signal = meta is null ? null : JsonNode.Parse(meta)?["signal"];
            if ((long?)signal?["by"] == me && (long?)signal?["postId"] == post.Id)
            {
                var batch = new Batch();
                ThreadCommands.ReopenThread(ctx, batch, t, me);
                return (batch.Events, null);
            }
            return none;
        }
        if (emoji == Stop && added && answers)
        {
            var turn = ctx.Query<(string? Turn, long? Behalf)>("SELECT turn, behalf FROM open_turns WHERE thread_id=@t AND agent_id=@a", new { t, a = agent.Id }).FirstOrDefault();
            if (turn.Turn is null) return none;                // nothing running: a 🛑 after the fact is only a reaction
            var evs = new List<NewEvent> { new($"thread-{t}", "TurnStopRequested", new { threadId = t, agentId = agent.Id, turn = turn.Turn, postId = post.Id }, me, turn.Behalf, turn.Turn) };
            // its asks still waiting in this thread are answered "cancelled", as a denial by whoever stopped it
            var asks = ctx.Query<(long Id, string Meta)>("SELECT id, meta FROM posts WHERE thread_id=@t AND kind='ask' AND deleted=0", new { t })
                .Select(a => (a.Id, Meta: JsonNode.Parse(a.Meta)!))
                .Where(a => (string?)a.Meta["status"] == "pending" && (long?)a.Meta["agentId"] == agent.Id && a.Meta["about"] is null && a.Meta["egress"] is null && a.Meta["requestId"] is not null)
                .ToList();
            foreach (var a in asks)
                evs.Add(new NewEvent($"thread-{t}", "PermissionDenied", new { postId = a.Id, requestId = (string)a.Meta["requestId"]!, agentId = agent.Id, optionId = (string?)null, stopped = true }, me, turn.Behalf, turn.Turn));
            return (evs, new StopRequest(agent.Id, t, asks.Select(a => (string)a.Meta["requestId"]!).ToList()));
        }
        return none;
    }

    static string FirstLine(string body)
    {
        var line = body.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        return line.Length > 120 ? line[..120].TrimEnd() + "…" : line;
    }
}
