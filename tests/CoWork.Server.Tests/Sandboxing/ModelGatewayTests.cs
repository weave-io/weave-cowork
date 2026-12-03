using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// The model gateway: a sandbox calls the server's models with its thread token; the gateway forwards with the server's key (a secret the
/// sandbox never holds), streams the answer back and counts the call against the thread, in the turn it belongs to, for whoever asked.
/// </summary>
public class ModelGatewayTests
{
    const string ServersKey = "sk-server-secret-123";

    /// <summary>The provider and the sandbox's runner stay up for as long as the test needs them.</summary>
    sealed record ModelCall(FakeUpstream Provider, FakeSandbox Box, long Thread, string ThreadToken, HttpResponseMessage Response) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() { await Box.DisposeAsync(); await Provider.DisposeAsync(); }
    }

    /// <summary>Alex set the model provider with the server's key; Rosa's sandbox is in its turn and calls the model through the gateway.</summary>
    static async Task<ModelCall> AModelCallFromASandbox(TeamAgentWorld w)
    {
        var up = await w.AModelProvider(ServersKey);
        var (thread, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        var res = await w.App.ClientWith(spec.ThreadToken).CallModel();
        await res.Content.LoadIntoBufferAsync();
        return new ModelCall(up, box, thread, spec.ThreadToken, res);
    }

    /// <summary>A model call from a sandbox, once the gateway has recorded its usage.</summary>
    static async Task<ModelCall> AModelCallCounted(TeamAgentWorld w)
    {
        var call = await AModelCallFromASandbox(w);
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'") == 1, "the usage");
        return call;
    }

    [Fact]
    public async Task ModelSettings_ByAPersonWhoIsNotAdmin_AreForbidden()
    {
        await using var up = await FakeUpstream.Start();
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PutAsJsonAsync("/api/settings/models", new { kind = "openai-compatible", baseUrl = up.BaseUrl, apiKey = "x" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Gateway_WithoutAToken_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.CreateClient().PostAsJsonAsync("/gateway/v1/chat/completions", new { model = "claude-haiku-4.5" });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Gateway_WithATokenTheServerDidNotGive_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.ClientWith("not-a-token").PostAsJsonAsync("/gateway/v1/chat/completions", new { model = "claude-haiku-4.5" });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Gateway_WithAPersonalAgentsRunnerToken_IsUnauthorized()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");

        var res = await w.App.ClientWith(reviewer.Token).GetAsync("/gateway/v1/models");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);         // its owner pays for its models
    }

    [Fact]
    public async Task Models_WithAThreadToken_ListTheTeamAgentsModel()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider(ServersKey);
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        var models = await w.App.ClientWith(spec.ThreadToken).GetFromJsonAsync<JsonElement>("/gateway/v1/models");

        Assert.Equal("claude-haiku-4.5", models.GetProperty("data")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task ChatCompletions_WithAThreadToken_StreamThePromptsAnswerBack()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallFromASandbox(w);
        var res = call.Response;

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.StartsWith("text/event-stream", res.Content.Headers.ContentType!.ToString());
        var text = await res.Content.ReadAsStringAsync();
        Assert.Contains("\"content\":\"round\"", text); Assert.Contains("\"content\":\"Tax\"", text); Assert.Contains("data: [DONE]", text);
    }

    [Fact]
    public async Task ChatCompletions_WithAThreadToken_ReachTheProviderOnceWithTheServersKey()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallFromASandbox(w);

        Assert.Equal("Bearer " + ServersKey, Assert.Single(call.Provider.Seen).Authorization);
    }

    [Fact]
    public async Task ChatCompletions_WithAThreadToken_AskTheProviderForTheUsage()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallFromASandbox(w);

        Assert.True(JsonDocument.Parse(Assert.Single(call.Provider.Seen).Body).RootElement.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
    }

    [Fact]
    public async Task ChatCompletions_WithAThreadToken_DoNotPassTheThreadTokenOn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallFromASandbox(w);

        Assert.DoesNotContain(call.ThreadToken, Assert.Single(call.Provider.Seen).Body);
    }

    [Fact]
    public async Task ChatCompletions_CountTheCallInTheTurnItBelongsTo()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallCounted(w);

        Assert.Equal(w.Scalar<string>("SELECT correlation FROM events WHERE type='TurnStarted'"), w.Scalar<string>("SELECT correlation FROM events WHERE type='ModelUsageRecorded'"));
    }

    [Fact]
    public async Task ChatCompletions_CountTheCallForWhoeverAsked()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallCounted(w);

        Assert.Equal(w.Rosa.Id, w.Scalar<long>("SELECT on_behalf_of FROM events WHERE type='ModelUsageRecorded'"));
    }

    [Fact]
    public async Task ChatCompletions_RecordTheProvidersTokensAndCost()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallCounted(w);

        var data = JsonDocument.Parse(w.Scalar<string>("SELECT data FROM events WHERE type='ModelUsageRecorded'")!).RootElement;
        Assert.Equal((120, 7, 0.0012), (data.GetProperty("promptTokens").GetInt32(), data.GetProperty("completionTokens").GetInt32(), data.GetProperty("cost").GetDouble()));
    }

    [Fact]
    public async Task ChatCompletions_AddToTheThreadsUsageForTheTurn()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallCounted(w);
        var thread = call.Thread;

        var turn = w.Scalar<string>("SELECT correlation FROM events WHERE type='TurnStarted'");
        Assert.Equal((1L, 120L, 7L), w.App.Sql().QueryFirst<(long, long, long)>("SELECT calls, prompt_tokens, completion_tokens FROM model_usage WHERE thread_id=@thread AND turn=@turn", new { thread, turn }));
    }

    [Fact]
    public async Task ModelSettings_KeepTheProvidersKeyOutOfTheEventLog()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var call = await AModelCallCounted(w);

        Assert.DoesNotContain(ServersKey, string.Concat(w.App.Sql().Query<string>("SELECT data FROM events")));
    }

    [Fact]
    public async Task ModelSettings_KeepTheProvidersKeyAsAServerSecret()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await using var up = await w.AModelProvider(ServersKey);

        Assert.Equal(ServersKey, w.Scalar<string>("SELECT value FROM server_secrets WHERE key='model_api_key'"));
    }

    [Fact]
    public async Task ServerSettings_SayThereIsAProviderKeyWithoutShowingIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider(ServersKey);

        var settings = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/settings/server");

        Assert.True(settings.GetProperty("models").GetProperty("hasKey").GetBoolean());
        Assert.DoesNotContain("sk-server", settings.GetRawText());
    }
}
