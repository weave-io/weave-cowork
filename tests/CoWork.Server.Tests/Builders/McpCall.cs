using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server.Tests;

/// <summary>A JSON-RPC call to /mcp as an agent's harness makes it: with a runner's or a thread's token, for a thread.</summary>
public static class McpCall
{
    public static async Task<(HttpStatusCode Status, JsonNode? Body)> Send(TestApp app, string token, string method, object? @params = null, long? thread = null)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (thread is not null) http.DefaultRequestHeaders.Add("X-Cowork-Thread", thread.ToString());
        var res = await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id = 1, method, @params });
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    /// <summary>Calls one of CoWork's tools and returns its text and whether it is an error.</summary>
    public static async Task<(string Text, bool Error)> Tool(TestApp app, string token, string name, object args, long? thread = null)
    {
        var (status, body) = await Send(app, token, "tools/call", new { name, arguments = args }, thread);
        Assert.Equal(HttpStatusCode.OK, status);
        return ((string)body!["result"]!["content"]![0]!["text"]!, (bool)body["result"]!["isError"]!);
    }
}
