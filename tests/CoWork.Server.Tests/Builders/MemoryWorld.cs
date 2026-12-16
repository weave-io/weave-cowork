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
