using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// The gateway speaks Anthropic's messages API (docs/build/model-providers.md, PR 2), as Claude Code calls it: <c>POST /gateway/v1/messages?beta=true</c>,
/// streamed, with the thread token as a bearer (or as <c>x-api-key</c>). It forwards to the thread's agent's provider with that provider's key,
/// passes Anthropic's headers and the stream through unchanged, counts the call (cache reads and writes as prompt tokens) and holds it to the
/// project's budget, as it does chat completions.
/// </summary>
public class AnthropicMessagesGatewayTests
{
    const string Beta = "claude-code-20250219,interleaved-thinking-2025-05-14,fine-grained-tool-streaming-2025-05-14";

    /// <summary>The researcher's provider is Lumen Labs' Anthropic-compatible proxy; Rosa's sandbox is in its turn with its thread token.</summary>
    sealed record AClaudeSandbox(TeamAgentWorld W, FakeAnthropic Provider, FakeSandbox Box, long Thread, string ThreadToken) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Box.DisposeAsync(); await Provider.DisposeAsync(); }
    }

    static async Task<AClaudeSandbox> AResearcherOnAnAnthropicProvider(TeamAgentWorld w, object? budget = null)
    {
        var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var proxy = await w.Alex.AddsAnAnthropicCompatibleProvider(up);
        await w.MovesTheResearcherTo(proxy, "claude-sonnet-5-5");
        if (budget is not null) (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/budget", budget)).EnsureSuccessStatusCode();
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        while (up.Seen.TryDequeue(out _)) { }                      // what the check sent isn't what these tests are about
        return new AClaudeSandbox(w, up, box, thread, spec.ThreadToken);
    }

    /// <summary>A message as Claude Code sends it: streamed, to /v1/messages?beta=true, with its beta list.</summary>
    static Task<HttpResponseMessage> SendMessage(HttpClient gateway, bool stream = true, string path = "/gateway/v1/messages?beta=true")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(JsonSerializer.Serialize(new { model = "claude-sonnet-5-5", max_tokens = 1024, stream, messages = new[] { new { role = "user", content = "hi" } } }),
                Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        req.Headers.TryAddWithoutValidation("anthropic-beta", Beta);
        return gateway.SendAsync(req);
    }

    static async Task<HttpResponseMessage> ACallCounted(AClaudeSandbox s, bool stream = true)
    {
        var res = await SendMessage(s.W.App.ClientWith(s.ThreadToken), stream);
        await res.Content.LoadIntoBufferAsync();
        await Wait.Until(() => s.W.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'") == 1, "the usage");
        return res;
    }

    static JsonElement Usage(TeamAgentWorld w) => JsonDocument.Parse(w.Scalar<string>("SELECT data FROM events WHERE type='ModelUsageRecorded'")!).RootElement;

    [Fact]
    public async Task Messages_WithAThreadToken_StreamTheAnswerBackAsAnthropicSentIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        var res = await SendMessage(w.App.ClientWith(s.ThreadToken));

        Assert.StartsWith("text/event-stream", res.Content.Headers.ContentType!.ToString());
        var text = await res.Content.ReadAsStringAsync();
        Assert.Contains("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"Tax\"}}\n\n", text);
        Assert.Contains("event: message_stop", text);
    }

    [Fact]
    public async Task Messages_ReachTheAgentsProviderWithItsKey_AndNotTheThreadToken()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await (await SendMessage(w.App.ClientWith(s.ThreadToken))).Content.ReadAsStringAsync();

        var seen = Assert.Single(s.Provider.Messages);
        Assert.Equal((ModelProviderBuilders.ProxyKey, "Bearer " + ModelProviderBuilders.ProxyKey), (seen.ApiKey, seen.Authorization));
    }

    [Fact]
    public async Task Messages_PassThePathQueryAndAnthropicsHeadersThroughUnchanged()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await (await SendMessage(w.App.ClientWith(s.ThreadToken))).Content.ReadAsStringAsync();

        var seen = Assert.Single(s.Provider.Messages);
        Assert.Equal(("/v1/messages?beta=true", Beta, "2023-06-01"), (seen.PathAndQuery, seen.Beta, seen.Version));
    }

    [Fact]
    public async Task Messages_TakeTheThreadTokenAsXApiKey()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);
        var gateway = w.App.CreateClient();
        gateway.DefaultRequestHeaders.Add("x-api-key", s.ThreadToken);

        var res = await SendMessage(gateway);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Messages_WithoutAThreadToken_AreRefusedInAnthropicsShape()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await SendMessage(w.App.CreateClient());

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        var error = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("error", "authentication_error"), (error.GetProperty("type").GetString(), error.GetProperty("error").GetProperty("type").GetString()));
    }

    [Fact]
    public async Task Messages_Streamed_CountCacheReadsAndWritesAsPromptTokens()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await ACallCounted(s);

        var usage = Usage(w);
        Assert.Equal((1820, 340, 2160), (usage.GetProperty("promptTokens").GetInt32(), usage.GetProperty("completionTokens").GetInt32(), usage.GetProperty("totalTokens").GetInt32()));
    }

    [Fact]
    public async Task Messages_NotStreamed_CountTheUsageInTheAnswer()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await ACallCounted(s, stream: false);

        var usage = Usage(w);
        Assert.Equal((1820, 340), (usage.GetProperty("promptTokens").GetInt32(), usage.GetProperty("completionTokens").GetInt32()));
    }

    [Fact]
    public async Task Messages_RecordNoCost_BecauseAnthropicReportsNone()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await ACallCounted(s);

        Assert.Equal(JsonValueKind.Null, Usage(w).GetProperty("cost").ValueKind);
    }

    [Fact]
    public async Task Messages_CountTheCallInTheTurnItBelongsTo()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        await ACallCounted(s);

        Assert.Equal(w.Scalar<string>("SELECT correlation FROM events WHERE type='TurnStarted'"), w.Scalar<string>("SELECT correlation FROM events WHERE type='ModelUsageRecorded'"));
    }

    [Fact]
    public async Task Messages_AtTheThreadsTokenCap_AreRefusedWithTheCapsWords_AndNotSent()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w, new { threadTokens = 2000, monthTokens = 100_000 });
        await ACallCounted(s);                                     // 2,160 tokens: at the cap

        var res = await SendMessage(w.App.ClientWith(s.ThreadToken));

        Assert.Equal((HttpStatusCode)402, res.StatusCode);
        var error = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error");
        Assert.Equal("budget_exceeded", error.GetProperty("type").GetString());
        Assert.Single(s.Provider.Messages);
    }

    [Fact]
    public async Task Messages_ForAnAgentWhoseProviderSpeaksOnlyOpenAisApi_AreRefusedWithWhy()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        var res = await SendMessage(w.App.ClientWith(spec.ThreadToken));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("doesn't speak Anthropic's messages API", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CountTokens_ReachTheProvider_AndAreNotCountedAsACall()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        var res = await SendMessage(w.App.ClientWith(s.ThreadToken), stream: false, path: "/gateway/v1/messages/count_tokens?beta=true");

        Assert.Equal(42, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("input_tokens").GetInt32());
        Assert.Equal(0, w.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'"));
    }

    [Fact]
    public async Task Models_ReadAsAnthropicsList()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var s = await AResearcherOnAnAnthropicProvider(w);

        var models = await w.App.ClientWith(s.ThreadToken).GetFromJsonAsync<JsonElement>("/gateway/v1/models");

        var model = models.GetProperty("data")[0];
        Assert.Equal(("model", "claude-sonnet-5-5", false), (model.GetProperty("type").GetString(), model.GetProperty("id").GetString(), models.GetProperty("has_more").GetBoolean()));
    }
}

/// <summary>
/// The reply that ends a team agent's turn says, in small type, which harness answered and whose models it used: "Claude Code ·
/// claude-sonnet-5-5 · 2k tokens" (step 6 of mockups/cowork/model-providers.html).
/// </summary>
public class ReplyTurnUsageTests
{
    /// <summary>reviewer (the researcher, on Claude Code with Own proxy) answers Rosa after one model call, and ends its turn.</summary>
    static async Task<(TeamAgentWorld W, FakeAnthropic Up, FakeSandbox Box, long Thread)> AClaudeCodeReply()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var proxy = await w.Alex.AddsAnAnthropicCompatibleProvider(up);
        (await w.Alex.Http.PutAsJsonAsync($"/api/agents/{w.ResearcherId}", new { harnessProfile = "claude-code", modelProviderId = proxy, model = "claude-sonnet-5-5" })).EnsureSuccessStatusCode();
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        var call = new HttpRequestMessage(HttpMethod.Post, "/gateway/v1/messages?beta=true")
        { Content = JsonContent.Create(new { model = "claude-sonnet-5-5", max_tokens = 64, stream = true, messages = new[] { new { role = "user", content = "hi" } } }) };
        await (await w.App.ClientWith(spec.ThreadToken).SendAsync(call)).Content.ReadAsStringAsync();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'") == 1, "the usage");
        await box.Say("It rounds to the cent."); await box.End();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='TurnEnded'") == 1, "the turn's end");
        return (w, up, box, thread);
    }

    static async Task<JsonElement> TheReply(TeamAgentWorld w, long thread) =>
        (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("replies").EnumerateArray().Last(r => r.GetProperty("kind").GetString() == "text");

    [Fact]
    public async Task Reply_ThatEndsATeamAgentsTurn_SaysTheHarnessTheModelAndTheTokens()
    {
        var (w, up, box, thread) = await AClaudeCodeReply();
        await using var _ = w; await using var __ = up; await using var ___ = box;

        var usage = (await TheReply(w, thread)).GetProperty("turnUsage");

        Assert.Equal(("Claude Code", "claude-sonnet-5-5", 2160), (usage.GetProperty("harness").GetString(), usage.GetProperty("model").GetString(), usage.GetProperty("tokens").GetInt32()));
    }

    [Fact]
    public async Task Post_ThatStartedTheThread_SaysNothingAboutModels()
    {
        var (w, up, box, thread) = await AClaudeCodeReply();
        await using var _ = w; await using var __ = up; await using var ___ = box;

        var root = (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("root");

        Assert.Equal(JsonValueKind.Null, root.GetProperty("turnUsage").ValueKind);
    }
}
