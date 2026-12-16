using System.Text;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// The Library's tools for agents (docs/build/library.md, slice 3). cowork_catalogue_search, for any agent: the cards it may see (every source in
/// its boundary), found by their topics and facts. And the card cowork_resolve_thread may take, which it sends to Library as Draft card.
/// </summary>
public static class CatalogueTools
{
    public const string SearchTool = "cowork_catalogue_search";

    public static JsonObject SearchDefinition() => new()
    {
        ["name"] = SearchTool,
        ["description"] = "Search what projects' libraries have filed: cards about finished threads, each with its topics and its dated facts, and the thread it came from. " +
            "Cards are found by their words and by what they mean, so \"seat price\" finds a card that says \"€12 a seat a month\". Look here first for what was decided or found before; then read the thread with cowork_read_channel (around the posts a fact came from) if you need more. " +
            "Only cards whose sources you may see. Unconfirmed cards are drafts the librarian hasn't confirmed yet; a fact marked possibly out of date " +
            "hasn't been confirmed in six months, so check its thread before relying on it.",
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Words to look for in cards' topics and facts. Empty with a topic: that topic's cards, newest first." },
                ["topic"] = new JsonObject { ["type"] = "string", ["description"] = "Only cards under this topic (case doesn't matter), like Upgrades." },
            },
            ["required"] = new JsonArray(),
        },
    };

    /// <summary>The card cowork_resolve_thread takes, besides the outcome.</summary>
    public static JsonObject CardProperty() => new()
    {
        ["type"] = "object",
        ["description"] = "Optional, when the project's library is on: a card for the library, so others find what this thread decided or found. A few short topics and " +
            "the facts in it, each one dated statement that stands on its own.",
        ["properties"] = new JsonObject
        {
            ["topics"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" }, ["description"] = $"1 to {Cards.MaxTopics} short topic names, like \"Upgrades\" or \"Pricing and packaging\"." },
            ["facts"] = new JsonObject
            {
                ["type"] = "array",
                ["description"] = $"1 to {Cards.MaxFacts} facts.",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["text"] = new JsonObject { ["type"] = "string", ["description"] = "One statement, like: The upgrade button says \"Move to Team\"." },
                        ["holdsFrom"] = new JsonObject { ["type"] = "string", ["description"] = "The day it holds from, yyyy-mm-dd, if the thread said." },
                        ["posts"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["description"] = "The ids of this thread's posts it came from." },
                    },
                    ["required"] = new JsonArray("text"),
                },
            },
        },
        ["required"] = new JsonArray("topics", "facts"),
    };

    /// <summary>The cards for the words, by their words and (with the embedding model loaded) by their meaning, slice 7.</summary>
    public static (string, bool, object) Search(Db db, Vectors vectors, Mcp.Caller who, JsonObject args)
    {
        var query = ((string?)args["query"])?.Trim() ?? "";
        var topic = ((string?)args["topic"])?.Trim();
        var terms = SearchQuery.Parse(query).Terms;
        if (terms.Count == 0 && string.IsNullOrEmpty(topic)) return ("Say what to look for, or a topic.", true, new { query });
        var vector = vectors.Query(terms);
        using var c = db.Open();
        var cards = Catalogue.Cards(c, who.AgentId, FilingTools.Visibility(c, who), topic: topic, query: query, limit: 10, vector: vector);      // in a filing round, its audience only
        var what = string.IsNullOrEmpty(topic) ? $"\"{query}\"" : query.Length == 0 ? $"the topic {topic}" : $"\"{query}\" under {topic}";
        if (cards.Count == 0) return ($"No cards for {what} in what {who.Handle} may see.", false, new { query, topic, found = 0 });
        var sb = new StringBuilder();
        sb.Line($"{cards.Count} {(cards.Count == 1 ? "card" : "cards")} for {what}:");
        foreach (var k in cards)
        {
            // who drafted it by name, never as @handle: an answer that copies it would mention that agent and give it work
            var by = Q.Member(c, k.DraftedBy)?.DisplayName ?? "an agent";
            var corrected = k.CorrectedBy is { } who2 ? $", corrected by {Q.Member(c, who2)?.DisplayName ?? "someone"}" : "";
            sb.Line($"- {k.Id}: “{k.Source.Title}” (thread {k.Source.ThreadId} in #{k.Source.ChannelName}{(k.Project is null ? "" : $", {k.Project}")}; drafted by {by}, {(k.Confirmed ? "confirmed" : "unconfirmed")}{corrected}). Topics: {string.Join(", ", k.Topics)}.");
            foreach (var f in k.Facts)
            {
                var about = new[] { f.HoldsFrom is null ? null : $"from {f.HoldsFrom}", f.Flagged ? "possibly out of date: nobody has confirmed it in six months" : null }.OfType<string>().ToList();
                sb.Line($"  - {f.Id}{(about.Count == 0 ? "" : $" ({string.Join("; ", about)})")}: {f.Text}{(f.Posts.Length == 0 ? "" : $" [posts {string.Join(", ", f.Posts)}]")}");
            }
        }
        sb.Line(Mcp.MentionHow);
        return (sb.ToString().TrimEnd(), false, new { query, topic, found = cards.Count, cards = cards.Select(k => k.Id).ToArray() });
    }
}
