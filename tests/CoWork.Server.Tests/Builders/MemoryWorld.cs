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
    public static Task<(string Text, bool Error)> Remember(this ResearcherThread t, string text, string how = "Saw it happen in CI.", string? kind = null, string? replaces = null) =>
        McpCall.Tool(t.W.App, t.Token, "cowork_remember", new { text, how, kind, replaces });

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
