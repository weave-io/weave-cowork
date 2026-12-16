using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Filing (Library, slices 4 and 5): the researcher holds the librarian role in the Checkout app (<see cref="CardWorld.LibraryOn"/>);
/// people settle things between themselves and archive the thread, the writer drafts cards as it resolves its threads, and the researcher works
/// through the filing queue in a thread of its own.</summary>
public static class FilingWorld
{
    /// <summary>The Checkout app with its library on, the researcher holding the role, and room for four sandboxes.</summary>
    public static async Task<TeamAgentWorld> CheckoutAppWithItsLibraryOn()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 4);
        await w.LibraryOn();
        return w;
    }

    /// <summary>Rosa asks the researcher, the librarian, to file what's waiting: its thread, with its turn open.</summary>
    public static Task<ResearcherThread> TheLibrarianAtWork(this TeamAgentWorld w) => ResearcherThread.StartedBy(x => x.Rosa, "@researcher file what's waiting in the library", w);

    public static Task<(string Text, bool Error)> Call(this ResearcherThread t, string tool, object args) => McpCall.Tool(t.W.App, t.Token, tool, args);

    /// <summary>Rosa opens <paramref name="title"/> in <paramref name="channel"/> (default #checkout-app), Alex answers in its thread, and Alex, who
    /// leads the project, archives it without anyone resolving it. Returns the thread.</summary>
    public static async Task<long> PeopleSettle(this TeamAgentWorld w, string title = "Packaging v3 sign-off", long? channel = null)
    {
        var ch = channel ?? w.Channel;
        var root = (await w.Rosa.Post(ch, $"{title}: Team goes to €12 a seat a month from 1 February.")).GetProperty("id").GetInt64();
        await w.Alex.Post(ch, "Agreed, and existing customers keep €10 until renewal.", root);
        (await w.Alex.Http.PostAsync($"/api/threads/{root}/archive", null)).EnsureSuccessStatusCode();
        return root;
    }

    /// <summary>Alex makes #leads, a private channel in the Checkout app with Rosa in it, and not Sam or the researcher.</summary>
    public static async Task<long> PrivateLeadsWithRosa(this TeamAgentWorld w)
    {
        var r = await w.Alex.Http.PostAsJsonAsync("/api/channels", new { name = "leads", isPrivate = true, projectId = w.ProjectId });
        var leads = (await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();
        return leads;
    }

    /// <summary>The writer resolves a thread of its own with <paramref name="card"/>: the draft's id, and the writer's thread.</summary>
    public static async Task<(string CardId, ResearcherThread Thread)> WriterDrafts(this TeamAgentWorld w, object card, string title = "Price change")
    {
        var writer = await w.WritersThread();
        var (_, error) = await writer.ResolveWithCard(card, title);
        Assert.False(error);
        return (w.App.Sql().ExecuteScalar<string>("SELECT card_id FROM filing_queue WHERE kind='thread' AND ref_id=@t", new { t = writer.Thread })!, writer);
    }

    /// <summary>The researcher, which is also the librarian, resolves a thread of its own in a private #leads (Rosa and the researcher in it, not
    /// Sam) with a card about the upgrade screen: the draft's id, and the researcher's thread in #leads.</summary>
    public static async Task<(string CardId, ResearcherThread Thread)> DraftInPrivateLeads(this TeamAgentWorld w)
    {
        var leads = await w.ThreadInPrivateLeads();
        var (text, error) = await leads.ResolveWithCard(CardWorld.UpgradeCopy());
        Assert.False(error, text);
        return (w.App.Sql().ExecuteScalar<string>("SELECT card_id FROM filing_queue WHERE kind='thread' AND ref_id=@t", new { t = leads.Thread })!, leads);
    }

    /// <summary>The librarian files the people's thread <paramref name="thread"/> under Pricing and packaging with one fact: the card's id.</summary>
    public static async Task<string> FilesTheOldPrice(this ResearcherThread librarian, long thread)
    {
        var (text, error) = await librarian.Call("cowork_file_card", new { source = $"thread-{thread}", topics = new[] { "Pricing and packaging" },
            facts = new[] { new { text = "Team plan is €10 a seat a month.", holdsFrom = "2026-06-14" } } });
        Assert.False(error, text);
        return librarian.W.App.Sql().ExecuteScalar<string>("SELECT card_id FROM filing_queue WHERE kind='thread' AND ref_id=@thread", new { thread })!;
    }

    public static List<string> FactsOf(this TeamAgentWorld w, string cardId) =>
        w.App.Sql().Query<string>("SELECT fact_id FROM library_facts WHERE card_id=@cardId ORDER BY rowid", new { cardId }).ToList();

    /// <summary>The sources waiting in the Checkout app's queue, whoever may see them.</summary>
    public static List<string> Waiting(this TeamAgentWorld w) =>
        w.App.Sql().Query<string>("SELECT COALESCE(card_id, kind || '-' || ref_id) FROM filing_queue WHERE project_id=@p AND state='waiting' ORDER BY position", new { p = w.ProjectId }).ToList();

    public static async Task<JsonElement> TopicFacts(this Person who, long project, string topic)
    {
        var r = await who.Http.GetAsync($"/api/projects/{project}/library/facts?topic={Uri.EscapeDataString(topic)}");
        return await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }

    public static async Task<JsonElement> FilingTab(this Person who, long project)
    {
        var r = await who.Http.GetAsync($"/api/projects/{project}/library/filing");
        return await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>Every row of the filing queue's tables, as text, to compare one with another.</summary>
    public static string FilingRows(this TestApp app)
    {
        using var c = app.Sql();
        return string.Join('\n', new[] { "filing_queue", "library_topics", "library_topic_changes", "library_channels", "filing_rounds" }
            .SelectMany(t => c.Query($"SELECT * FROM {t} ORDER BY 1, 2, 3").Select(r => t + ": " + string.Join('|', ((IDictionary<string, object?>)r).Values))));
    }

    /// <summary>The filing rounds' automation, at <paramref name="at"/> (default now): how many rounds it started.</summary>
    public static Task<int> FilingRounds(this TeamAgentWorld w, long? at = null) => w.App.Services.GetRequiredService<FilingRoundTimer>().StartDue(at ?? Db.Now());

    /// <summary>The next round's sandbox starts and its runner gets the round: the librarian's thread, with its turn open.</summary>
    public static async Task<ResearcherThread> NextRound(this TeamAgentWorld w)
    {
        var create = await w.Pool.Next<CreateSandbox>();
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, create.Spec.ThreadId, box) { First = await box.NextDelivery() };
    }

    /// <summary>Rosa's private #leads with the researcher added to it.</summary>
    public static async Task<long> PrivateLeadsWithTheResearcher(this TeamAgentWorld w)
    {
        var leads = await w.PrivateLeadsWithRosa();
        (await w.Alex.Http.PutAsync($"/api/channels/{leads}/members/{w.ResearcherId}", null)).EnsureSuccessStatusCode();
        return leads;
    }

    /// <summary>The kind of the channel a round's thread is in, and that channel's id.</summary>
    public static (string Kind, long ChannelId) WhereTheRoundIs(this TeamAgentWorld w, long thread) =>
        w.App.Sql().QueryFirst<(string, long)>("SELECT ch.kind, ch.id FROM threads t JOIN channels ch ON ch.id=t.channel_id WHERE t.root_id=@thread", new { thread });
}
