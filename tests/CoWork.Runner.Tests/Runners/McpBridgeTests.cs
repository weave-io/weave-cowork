using System.Net;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The stdio bridge (cowork-runner mcp): a harness that can't take MCP over HTTP talks to it on stdin and stdout, and it posts to
/// CoWork's endpoint with the token and the thread from its environment.</summary>
public class McpBridgeTests
{
    const string APingAndANotification = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}\n{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n";

    /// <summary>CoWork's endpoint: remembers each post, answers a request (over two lines) and accepts a notification.</summary>
    sealed class AnEndpoint : HttpMessageHandler
    {
        public readonly List<(string? Auth, string? Thread, string Body)> Seen = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = await r.Content!.ReadAsStringAsync(ct);
            Seen.Add((r.Headers.Authorization?.ToString(), r.Headers.TryGetValues("X-Cowork-Thread", out var t) ? t.First() : null, body));
            if (!body.Contains("\"id\"")) return new HttpResponseMessage(HttpStatusCode.Accepted);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\n\"result\":{}}") };
        }
    }

    /// <summary>Runs the bridge with the runner's token and thread 7 in its environment.</summary>
    static async Task Bridge(string input, TextWriter output, AnEndpoint endpoint)
    {
        Environment.SetEnvironmentVariable("COWORK_MCP_TOKEN", "tok-9"); Environment.SetEnvironmentVariable("COWORK_MCP_THREAD", "7");
        try { await McpBridge.Run("http://server/mcp", new StringReader(input), output, endpoint); }
        finally { Environment.SetEnvironmentVariable("COWORK_MCP_TOKEN", null); Environment.SetEnvironmentVariable("COWORK_MCP_THREAD", null); }
    }

    [Fact]
    public async Task Run_EachLine_IsPostedToTheEndpoint()
    {
        var endpoint = new AnEndpoint();

        await Bridge(APingAndANotification, new StringWriter(), endpoint);

        Assert.Equal(2, endpoint.Seen.Count);
    }

    [Fact]
    public async Task Run_EachPost_CarriesTheTokenAndTheThreadFromTheEnvironment()
    {
        var endpoint = new AnEndpoint();

        await Bridge(APingAndANotification, new StringWriter(), endpoint);

        Assert.All(endpoint.Seen, s => Assert.Equal(("Bearer tok-9", "7"), (s.Auth, s.Thread)));
    }

    [Fact]
    public async Task Run_EachAnswer_IsWrittenOnOneLineAndANotificationGetsNone()
    {
        var output = new StringWriter();

        await Bridge(APingAndANotification, output, new AnEndpoint());

        Assert.Equal("{\"jsonrpc\":\"2.0\",\"id\":1, \"result\":{}}" + Environment.NewLine, output.ToString());      // the notification has no answer
    }
}
