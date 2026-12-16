using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests;

/// <summary>Cards from agents' own threads (Library, slice 3): the Checkout app's library turned on with the researcher holding the role, the
/// researcher resolving its thread with a card, and the catalogue as people and agents read it.</summary>
public static class CardWorld
{
    /// <summary>Alex, who leads the Checkout app, turns its library on and gives the librarian role to the researcher.</summary>
    public static async Task LibraryOn(this TeamAgentWorld w) =>
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/library", new { on = true, holderId = w.ResearcherId })).EnsureSuccessStatusCode();

    /// <summary>A card about the upgrade screen's copy: the topic Upgrades and one fact, from <paramref name="posts"/>.</summary>
    public static object UpgradeCopy(params long[] posts) => new
    {
        topics = new[] { "Upgrades" },
        facts = new object[] { new { text = "The upgrade button says \"Move to Team\".", holdsFrom = "2026-12-14", posts } },
    };

    public static Task<(string Text, bool Error)> ResolveWithCard(this ResearcherThread t, object card, string title = "Upgrade screen copy") =>
        McpCall.Tool(t.W.App, t.Token, "cowork_resolve_thread", new { title, summary = "The upgrade screen's copy is settled.", card });

    public static Task<(string Text, bool Error)> CatalogueSearch(this ResearcherThread t, object args) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_catalogue_search", args);

    /// <summary>Alex makes #leads, a private channel in the Checkout app with Rosa and the researcher in it (not Sam), and Rosa asks the researcher
    /// something there.</summary>
    public static async Task<ResearcherThread> ThreadInPrivateLeads(this TeamAgentWorld w)
    {
        var r = await w.Alex.Http.PostAsJsonAsync("/api/channels", new { name = "leads", isPrivate = true, projectId = w.ProjectId });
        var leads = (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        foreach (var member in new[] { w.Rosa.Id, w.ResearcherId })
            (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{member}", null)).EnsureSuccessStatusCode();
        var thread = (await w.Rosa.Post(leads, "@researcher what did we settle for the upgrade screen?")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, thread, box) { First = await box.NextDelivery() };
    }

    /// <summary>Alex makes a second team agent, the writer, enabled in the Checkout app, and Sam asks it something in #checkout-app.</summary>
    public static async Task<ResearcherThread> WritersThread(this TeamAgentWorld w)
    {
        var a = await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "writer", placement = "pool", image = "cowork-sandbox-opencode:2.4.1", model = "claude-haiku-4.5" });
        var writer = (await a.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/agents/{writer}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        var thread = (await w.Sam.Post(w.Channel, "@writer what does the upgrade button say?")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CreateSandbox>();
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, thread, box) { First = await box.NextDelivery() };
    }

    public static async Task<JsonElement> LibraryCards(this Person who, long project, string? topic = null)
    {
        var r = await who.Http.GetAsync($"/api/projects/{project}/library/cards{(topic is null ? "" : "?topic=" + Uri.EscapeDataString(topic))}");
        return await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<List<(string Name, int Cards)>> LibraryTopics(this Person who, long project)
    {
        var r = await who.Http.GetAsync($"/api/projects/{project}/library/topics");
        var body = await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("topics").EnumerateArray().Select(t => (t.GetProperty("name").GetString()!, t.GetProperty("cards").GetInt32())).ToList();
    }

    /// <summary>The source titles of the cards <paramref name="who"/> sees in the project.</summary>
    public static async Task<List<string>> CardTitles(this Person who, long project, string? topic = null) =>
        (await who.LibraryCards(project, topic)).GetProperty("cards").EnumerateArray().Select(k => k.GetProperty("source").GetProperty("title").GetString()!).ToList();

    /// <summary>Every row of the catalogue's tables, as text, to compare one catalogue with another.</summary>
    public static string CatalogueRows(this TestApp app)
    {
        using var c = app.Sql();
        return string.Join('\n', new[] { "catalogue_cards", "catalogue_sources", "catalogue_topics", "catalogue_card_topics", "catalogue_facts", "catalogue_titles", "catalogue_withdrawals" }
            .SelectMany(t => c.Query($"SELECT * FROM {t} ORDER BY 1, 2").Select(r => t + ": " + string.Join('|', ((IDictionary<string, object?>)r).Values))))
            + "\nfts: " + string.Join('|', c.Query<string>("SELECT rowid || ':' || title || ':' || topics || ':' || facts FROM catalogue_fts ORDER BY rowid"));
    }
}
