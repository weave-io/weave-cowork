using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>What a person reads about threads (the thread list, a channel's threads, one thread) and what an agent does to them, for the
/// thread tests.</summary>
static class ThreadQueries
{
    public static async Task<JsonElement> Json(HttpResponseMessage r) { r.EnsureSuccessStatusCode(); return await r.Content.ReadFromJsonAsync<JsonElement>(); }

    public static long Id(JsonElement post) => post.GetProperty("id").GetInt64();
    public static long RootId(JsonElement thread) => thread.GetProperty("rootId").GetInt64();
    public static string Title(JsonElement thread) => thread.GetProperty("title").GetString()!;
    public static (string Title, string TitleFrom) TitleAndWhence(JsonElement thread) => (Title(thread), thread.GetProperty("titleFrom").GetString()!);
    public static int Unread(JsonElement thread) => thread.GetProperty("unread").GetInt32();
    public static string State(JsonElement thread) => thread.GetProperty("status").GetProperty("state").GetString()!;

    /// <summary>The threads the thread list shows <paramref name="who"/> under <paramref name="channel"/>.</summary>
    public static async Task<JsonElement[]> Listed(Person who, long channel)
    {
        var list = await Json(await who.Http.GetAsync("/api/thread-list"));
        return list.EnumerateArray().Where(c => c.GetProperty("channelId").GetInt64() == channel).SelectMany(c => c.GetProperty("threads").EnumerateArray()).ToArray();
    }

    /// <summary>How many threads the thread list says <paramref name="channel"/> has, for <paramref name="who"/>.</summary>
    public static async Task<int> Total(Person who, long channel) =>
        (await Json(await who.Http.GetAsync("/api/thread-list"))).EnumerateArray().Where(c => c.GetProperty("channelId").GetInt64() == channel).Select(c => c.GetProperty("total").GetInt32()).FirstOrDefault();

    /// <summary>A channel's threads ("All threads"), filtered or not.</summary>
    public static async Task<long[]> Threads(Person who, long channel, string? filter = null) =>
        (await Json(await who.Http.GetAsync($"/api/channels/{channel}/threads" + (filter is null ? "" : $"?filter={filter}")))).EnumerateArray().Select(RootId).ToArray();

    /// <summary>One thread as a channel's threads describe it to <paramref name="who"/>.</summary>
    public static async Task<JsonElement> Thread(Person who, long channel, long root) =>
        (await Json(await who.Http.GetAsync($"/api/channels/{channel}/threads"))).EnumerateArray().First(t => RootId(t) == root);

    /// <summary>The agent resolves the thread with an outcome titled <paramref name="title"/>, over MCP with its runner's token.</summary>
    public static async Task Resolve(TestApp app, FakeRunner agent, long thread, string title)
    {
        var (_, error) = await McpCall.Tool(app, agent.Token, "cowork_resolve_thread", new { title, summary = title + "." }, thread);
        Assert.False(error);
    }

    /// <summary>Whether the audit has <paramref name="sentence"/>, as <paramref name="admin"/> reads it.</summary>
    public static async Task<bool> AuditSays(Person admin, string sentence) =>
        (await Json(await admin.Http.GetAsync("/api/audit"))).GetProperty("entries").EnumerateArray().Any(i => i.GetProperty("sentence").GetString() == sentence);
}
