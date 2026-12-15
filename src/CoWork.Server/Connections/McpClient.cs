using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>
/// CoWork as an MCP client of a service's hosted MCP server (Streamable HTTP), as the company: what the tool gateway sends on a sandbox's
/// behalf, and what a package kind asks itself (which account it acts in, what it reaches).
/// </summary>
public static class McpClient
{
    public const string Protocol = "2025-06-18";

    /// <summary>One message to the server: its status, the answer (as JSON, or the message that answers it in an event stream) and the session
    /// id it gave, if any. <paramref name="request"/>: a request, which gets an answer, rather than a notification.</summary>
    public static async Task<(HttpStatusCode Status, JsonNode? Answer, string? Session)> PostAsync(HttpClient http, Uri url, string service, string token,
        string? session, string method, JsonNode? @params, bool request, CancellationToken ct)
    {
        var id = request ? Guid.NewGuid().ToString("N")[..12] : null;
        var msg = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        if (id is not null) msg["id"] = id;
        if (@params is not null) msg["params"] = @params.DeepClone();
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(msg.ToJsonString(), Encoding.UTF8, "application/json") };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.ParseAdd("application/json"); req.Headers.Accept.ParseAdd("text/event-stream");
        req.Headers.TryAddWithoutValidation("MCP-Protocol-Version", Protocol);
        if (!string.IsNullOrEmpty(session)) req.Headers.TryAddWithoutValidation("Mcp-Session-Id", session);
        HttpResponseMessage res;
        try { res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct); }
        catch (HttpRequestException e) { throw new ConnectionException($"{service} couldn't be reached ({e.Message})."); }
        using (res)
        {
            var newSession = res.Headers.TryGetValues("Mcp-Session-Id", out var s) ? s.FirstOrDefault() : null;
            if (!res.IsSuccessStatusCode || id is null) return (res.StatusCode, null, newSession);
            if (res.Content.Headers.ContentType?.MediaType == "text/event-stream")
            {
                // an event stream: the message that answers this request, among whatever else the server sends first
                using var reader = new StreamReader(await res.Content.ReadAsStreamAsync(ct));
                var data = new StringBuilder();
                while (await reader.ReadLineAsync(ct) is { } line)
                {
                    if (line.StartsWith("data:")) { data.Append(line[5..].TrimStart()); continue; }
                    if (line.Length > 0 || data.Length == 0) continue;
                    JsonNode? m = null;
                    try { m = JsonNode.Parse(data.ToString()); } catch (JsonException) { }
                    data.Clear();
                    if (m is JsonObject o && (string?)o["id"] == id) return (res.StatusCode, o, newSession);
                }
                return (HttpStatusCode.BadGateway, null, newSession);
            }
            var text = await res.Content.ReadAsStringAsync(ct);
            try { return (res.StatusCode, JsonNode.Parse(text), newSession); }
            catch (JsonException) { return (HttpStatusCode.BadGateway, null, newSession); }
        }
    }

    /// <summary>One of the service's own tools, called once in a session of its own, as the company: the JSON its first text content holds.
    /// A refused token is an <see cref="UnauthorizedAccessException"/>; anything else that goes wrong is a <see cref="ConnectionException"/>.</summary>
    public static async Task<JsonNode?> CallToolAsync(HttpClient http, Uri url, string service, string token, string tool, JsonObject arguments, CancellationToken ct)
    {
        var init = new JsonObject { ["protocolVersion"] = Protocol, ["capabilities"] = new JsonObject(), ["clientInfo"] = new JsonObject { ["name"] = "cowork", ["version"] = "0.1" } };
        var (status, answer, session) = await PostAsync(http, url, service, token, null, "initialize", init, true, ct);
        Check(status, answer, service);
        await PostAsync(http, url, service, token, session, "notifications/initialized", null, false, ct);
        (status, answer, _) = await PostAsync(http, url, service, token, session, "tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments.DeepClone() }, true, ct);
        Check(status, answer, service);
        var result = answer!["result"];
        var text = (result?["content"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => (string?)c["type"] == "text")?["text"]?.GetValue<string>();
        if ((bool?)result?["isError"] == true) throw new ConnectionException($"{service}'s {tool} said: {text ?? "an error"}");
        try { if (text is not null) return JsonNode.Parse(text); } catch (JsonException) { }
        if (result?["structuredContent"] is JsonObject structured) return structured.DeepClone();
        throw new ConnectionException($"{service}'s {tool} didn't answer with JSON.");
    }

    static void Check(HttpStatusCode status, JsonNode? answer, string service)
    {
        if (status == HttpStatusCode.Unauthorized) throw new UnauthorizedAccessException($"{service} refused the token.");
        if ((int)status >= 400 || answer is null) throw new ConnectionException($"{service}'s MCP server said {(int)status}.");
        if (answer["error"] is { } e) throw new ConnectionException($"{service} said: {(string?)e["message"] ?? "an error"}");
    }
}
