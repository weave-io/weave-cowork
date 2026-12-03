using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Projects;

/// <summary>Reads a thread's status (starting, working, waiting, done) and its outcome as people see them.</summary>
static class ThreadStatusReader
{
    public static JsonElement? Of(JsonElement post) => post.TryGetProperty("threadStatus", out var s) && s.ValueKind == JsonValueKind.Object ? s : null;

    /// <summary>The thread's status as <paramref name="who"/> sees it on the thread's root post, or null when it has none.</summary>
    public static async Task<JsonElement?> Of(Person who, long thread) =>
        Of((await who.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("root"));

    public static async Task<string?> StateOf(Person who, long thread) => (await Of(who, thread))?.GetProperty("state").GetString();

    /// <summary>The meta of the thread's outcome post.</summary>
    public static JsonElement Outcome(TestApp app, long thread) =>
        JsonDocument.Parse(app.Sql().ExecuteScalar<string>("SELECT meta FROM posts WHERE kind='outcome' AND thread_id=@thread", new { thread })!).RootElement;
}
