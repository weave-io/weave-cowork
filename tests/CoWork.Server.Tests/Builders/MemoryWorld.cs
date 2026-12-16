using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>Memory (Agents): the researcher remembering in a thread, people reading and changing a layer, and the days of use a layer has had.</summary>
public static class MemoryWorld
{
    public const string MigrationTrap = "Migrations are numbered by hand: after a rebase, check main's last number and renumber yours on a clash.";

    /// <summary>The researcher remembers <paramref name="text"/> in its thread, as a lesson it learned (or, with <paramref name="kind"/> told, what
    /// whoever gave it the work said).</summary>
    public static Task<(string Text, bool Error)> Remember(this ResearcherThread t, string text, string how = "Saw it happen in CI.", string? kind = null, string? replaces = null,
        string? forWhom = null) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_remember", new { text, how, kind, replaces, @for = forWhom });

    /// <summary>What the person giving the work told the researcher ("from now on …"): told, so it goes to their own memory.</summary>
    public static Task<(string Text, bool Error)> RememberWhatTheySaid(this ResearcherThread t, string text) => t.Remember(text, "They said so.", kind: "told");

    /// <summary><paramref name="who"/> messages the researcher in their direct message with it (working in Checkout app), which opens a thread of
    /// its own; its sandbox starts and the runner has the message.</summary>
    public static async Task<ResearcherThread> DirectMessage(this TeamAgentWorld w, Person who, string text)
    {
        var dm = (await (await who.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.ResearcherId }, projectId = w.ProjectId })).EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        return await w.Opened(await who.Post(dm, text));
    }

    /// <summary><paramref name="who"/> talks privately with the researcher about <paramref name="thread"/>: a side conversation, stored as their
    /// direct message with it.</summary>
    public static async Task<ResearcherThread> SideConversation(this TeamAgentWorld w, Person who, long thread, string text)
    {
        var r = await who.Http.PostAsJsonAsync($"/api/threads/{thread}/side-conversations", new { agentId = w.ResearcherId, body = text });
        return await w.Opened((await r.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("threadId"));
    }

    /// <summary>Rosa makes the private #payments-incident in Checkout app (Sam isn't in it; Rosa adds the researcher) and asks the researcher
    /// <paramref name="text"/> there, or, when the channel exists, starts another thread in it.</summary>
    public static async Task<ResearcherThread> InPaymentsIncident(this TeamAgentWorld w, string text = "@researcher stop the retries for Northwind")
    {
        var incident = w.PaymentsIncident() ?? await w.MakePaymentsIncident();
        return await w.Opened(await w.Rosa.Post(incident, text));
    }

    /// <summary>The private #payments-incident, if Rosa made it.</summary>
    public static long? PaymentsIncident(this TeamAgentWorld w) => w.App.Sql().ExecuteScalar<long?>("SELECT id FROM channels WHERE name='payments-incident'");

    static async Task<long> MakePaymentsIncident(this TeamAgentWorld w)
    {
        var incident = (await (await w.Rosa.Http.PostAsJsonAsync("/api/channels", new { name = "payments-incident", isPrivate = true, projectId = w.ProjectId }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await w.Rosa.Http.PutAsync($"/api/channels/{incident}/members/{w.ResearcherId}", null)).EnsureSuccessStatusCode();
        return incident;
    }

    /// <summary><paramref name="who"/> joins #payments-incident (Rosa adds them).</summary>
    public static async Task JoinsPaymentsIncident(this TeamAgentWorld w, Person who) =>
        (await w.Rosa.Http.PutAsync($"/api/channels/{w.PaymentsIncident()}/members/{who.Id}", null)).EnsureSuccessStatusCode();

    /// <summary><paramref name="who"/> leaves #payments-incident.</summary>
    public static async Task LeavesPaymentsIncident(this TeamAgentWorld w, Person who) =>
        (await who.Http.DeleteAsync($"/api/channels/{w.PaymentsIncident()}/members/{who.Id}")).EnsureSuccessStatusCode();

    /// <summary>Rosa starts a group message with Sam and the researcher (working in Checkout app) and asks it <paramref name="text"/> there, or, when
    /// that group message exists, starts another thread in it.</summary>
    public static async Task<ResearcherThread> InAGroupMessage(this TeamAgentWorld w, string text = "@researcher which of the refund tests are flaky?")
    {
        var group = (await (await w.Rosa.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.Sam.Id, w.ResearcherId }, projectId = w.ProjectId }))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        return await w.Opened(await w.Rosa.Post(group, text));
    }

    /// <summary>The channel a thread is in.</summary>
    public static long ChannelOf(this ResearcherThread t) => t.W.App.Sql().ExecuteScalar<long>("SELECT channel_id FROM posts WHERE id=@t", new { t = t.Thread });

    /// <summary>Alex makes a second project, "Payments API", with Rosa and Sam and its channel #payments, and enables the researcher there.</summary>
    public static async Task<long> PaymentsApi(this TeamAgentWorld w)
    {
        var p = await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Payments API", about = "Payouts and refunds", memberIds = new[] { w.Rosa.Id, w.Sam.Id },
            folder = new { kind = "repository", name = "payments", url = "/srv/git/payments-api.git", branch = "main" }, channels = new[] { new { name = "payments", kind = "text" } } });
        var project = (await p.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{w.ResearcherId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return project;
    }

    /// <summary><paramref name="who"/> moves a memory to another layer.</summary>
    public static Task<HttpResponseMessage> Move(this Person who, string memoryId, string layer, long ownerId) =>
        who.Http.PostAsJsonAsync($"/api/memory/{memoryId}/move", new { layer, ownerId });

    /// <summary>The layers the memory page lists for <paramref name="who"/>, as "layer-ownerId".</summary>
    public static async Task<List<string>> Layers(this Person who)
    {
        var page = await who.Http.GetFromJsonAsync<JsonElement>("/api/memory");
        return page.GetProperty("layers").EnumerateArray().Select(l => $"{l.GetProperty("layer").GetString()}-{l.GetProperty("ownerId").GetInt64()}").ToList();
    }

    /// <summary>The researcher's thread on a post that just gave it work: its sandbox starts and the runner has the first message.</summary>
    static async Task<ResearcherThread> Opened(this TeamAgentWorld w, JsonElement post)
    {
        var thread = post.ValueKind == JsonValueKind.Number ? post.GetInt64() : post.GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CoWork.Contracts.CreateSandbox>();
        Assert.Equal(thread, create.Spec.ThreadId);
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, thread, box) { First = await box.NextDelivery() };
    }

    /// <summary><paramref name="who"/>'s own memory as Memory › Yours reads it, or as anyone else asks for it.</summary>
    public static Task<HttpResponseMessage> YoursOf(this Person who, Person whose) => who.Http.GetAsync($"/api/memory/person/{whose.Id}");

    /// <summary>The texts of <paramref name="who"/>'s own kept memories.</summary>
    public static async Task<List<string>> OwnTexts(this Person who)
    {
        var page = await (await who.YoursOf(who)).Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("memories").EnumerateArray().Select(m => m.GetProperty("memory").GetProperty("text").GetString()!).ToList();
    }

    /// <summary>The texts of the lessons waiting for <paramref name="who"/> to keep them.</summary>
    public static async Task<List<string>> Waiting(this Person who)
    {
        var page = await (await who.YoursOf(who)).Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("waiting").EnumerateArray().Select(m => m.GetProperty("memory").GetProperty("text").GetString()!).ToList();
    }

    /// <summary>The id of the last memory saved or suggested.</summary>
    public static string LastMemoryId(this TestApp app) =>
        app.Sql().ExecuteScalar<string>("SELECT json_extract(data,'$.memoryId') FROM events WHERE type IN ('MemorySaved','MemorySuggested') ORDER BY position DESC LIMIT 1")!;

    /// <summary><paramref name="who"/> marks one of their memories fine in shared threads.</summary>
    public static async Task MarkFineInSharedThreads(this Person who, string memoryId) =>
        (await who.Http.PutAsJsonAsync($"/api/memory/{memoryId}/shared", new { shared = true })).EnsureSuccessStatusCode();

    /// <summary><paramref name="who"/>'s switch "What agents learn about you".</summary>
    public static async Task WhatAgentsLearnAboutMe(this Person who, string learn) =>
        (await who.Http.PutAsJsonAsync("/api/memory/settings", new { learn })).EnsureSuccessStatusCode();

    /// <summary>Every place in the database that holds <paramref name="text"/>: "table" for each table with a row that has it in any column
    /// (the events table included).</summary>
    public static List<string> WhereTheDatabaseHolds(this TestApp app, string text)
    {
        using var c = app.Sql();
        var found = new List<string>();
        foreach (var table in c.Query<string>("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"))
        {
            var columns = c.Query<string>($"SELECT name FROM pragma_table_info('{table}')").ToList();
            var where = string.Join(" OR ", columns.Select(col => $"CAST(\"{col}\" AS TEXT) LIKE @like"));
            if (c.ExecuteScalar<int>($"SELECT COUNT(*) FROM \"{table}\" WHERE {where}", new { like = $"%{text}%" }) > 0) found.Add(table);
        }
        return found;
    }

    /// <summary>The id of the memory a successful cowork_remember named ("… as mem-…").</summary>
    public static string SavedId(this TestApp app) => app.Events("MemorySaved").Last().Str("memoryId")!;

    /// <summary>A layer as the memory page reads it for <paramref name="who"/>.</summary>
    public static async Task<HttpResponseMessage> Layer(this Person who, string layer, long ownerId) => await who.Http.GetAsync($"/api/memory/{layer}/{ownerId}");

    /// <summary>The texts of a layer's kept memories, as <paramref name="who"/> reads them.</summary>
    public static async Task<List<string>> Texts(this Person who, string layer, long ownerId)
    {
        var page = await (await who.Layer(layer, ownerId)).Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("memories").EnumerateArray().Select(m => m.GetProperty("text").GetString()!).ToList();
    }

    /// <summary>A person tells a layer something from the memory page.</summary>
    public static Task<HttpResponseMessage> Tell(this Person who, string layer, long ownerId, string text) =>
        who.Http.PostAsJsonAsync("/api/memory", new { layer, ownerId, text });

    /// <summary>Tasks started in the project on each of the next <paramref name="days"/> days (as if people gave its agents work then): its memory's
    /// days of use.</summary>
    public static void TasksStartedOnLaterDays(this TeamAgentWorld w, int days)
    {
        var store = w.App.Services.GetRequiredService<IEventStore>();
        for (var d = 1; d <= days; d++)
            store.Append([new NewEvent($"task-{900_000 + d}-{w.ResearcherId}", "TaskAccepted",
                new { agentId = w.ResearcherId, threadId = 900_000 + d, projectId = w.ProjectId, postId = 900_000 + d }, w.ResearcherId,
                OccurredAt: DateTimeOffset.UtcNow.AddDays(d).ToUnixTimeMilliseconds())]);
    }

    /// <summary>The thread's card for a memory: its post of kind memory.</summary>
    public static (string Body, string State) Card(this TestApp app, string memoryId)
    {
        var (body, meta) = app.Sql().QueryFirst<(string, string)>("SELECT body, meta FROM posts WHERE kind='memory' AND json_extract(meta,'$.memory.id')=@memoryId", new { memoryId });
        return (body, JsonDocument.Parse(meta).RootElement.GetProperty("memory").GetProperty("state").GetString()!);
    }
}
