using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Model providers (docs/build/model-providers.md, PR 1): an admin adds any number in Server settings → Models, each of one kind. CoWork checks a
/// provider before saving it (it lists the models and sends one tiny message), keeps its key encrypted in the server's secrets and never in an
/// event or an answer, and the gateway forwards a team agent's calls to that agent's own provider. The one provider set before there were several
/// is read as provider 1, and the team agents from then use it.
/// </summary>
public class ModelProviderTests
{
    static async Task<(TestApp App, Person Alex, Person Rosa)> AServer()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        var rosa = await app.Join(alex, "rosa", "Rosa");
        return (app, alex, rosa);
    }

    // ---- adding one ----

    [Fact]
    public async Task AddModelProvider_ThatWorks_IsListedWithItsModels()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        var id = await alex.AddsAnAnthropicCompatibleProvider(up);

        var listed = await alex.Provider(id);
        Assert.Equal(("Own proxy", true, 2), (listed.GetProperty("name").GetString(), listed.GetProperty("works").GetBoolean(), listed.GetProperty("models").GetArrayLength()));
    }

    [Fact]
    public async Task AddModelProvider_SendsOneTinyMessageToASmallModel()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        await alex.AddsAnAnthropicCompatibleProvider(up);

        var message = JsonDocument.Parse(Assert.Single(up.Messages).Body).RootElement;
        Assert.Equal(("claude-haiku-4-5", 1), (message.GetProperty("model").GetString(), message.GetProperty("max_tokens").GetInt32()));
    }

    [Fact]
    public async Task AddModelProvider_WithAKeyTheProviderRefuses_SaysWhatTheProviderAnswered()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        var res = await alex.AddProvider("anthropic-compatible", "Own proxy", up.BaseUrl, "sk-wrong");

        Assert.Equal((HttpStatusCode)422, res.StatusCode);
        Assert.Equal($"{up.BaseUrl} said 401 Unauthorized: it doesn't accept this key.", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AddModelProvider_WithAKeyTheProviderRefuses_SavesNothing()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        await alex.AddProvider("anthropic-compatible", "Own proxy", up.BaseUrl, "sk-wrong");

        Assert.Equal(0, app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE stream_id LIKE 'model-provider-%'"));
    }

    [Fact]
    public async Task AddModelProvider_WhoseAddressAnswersNothing_SaysItCouldNotBeReached()
    {
        var (app, alex, _) = await AServer();
        using var _ = app;

        var res = await alex.AddProvider("anthropic-compatible", "Own proxy", "http://127.0.0.1:9", ModelProviderBuilders.ProxyKey);

        Assert.Contains("http://127.0.0.1:9 couldn't be reached", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task CheckInTheDialog_OfAKeyThatWorks_SavesNothing()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        var res = await alex.Http.PostAsJsonAsync("/api/settings/models/providers/check", new { kind = "anthropic-compatible", name = "Own proxy", baseUrl = up.BaseUrl, apiKey = ModelProviderBuilders.ProxyKey });

        Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("check").GetProperty("works").GetBoolean());
        Assert.Empty(await alex.Providers());
    }

    [Fact]
    public async Task AddModelProvider_ByAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, _, rosa) = await AServer();
        using var _ = app;

        var res = await rosa.AddProvider("anthropic-compatible", "Own proxy", up.BaseUrl, ModelProviderBuilders.ProxyKey);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task AddModelProvider_OfAnthropic_CallsAnthropicsOwnApiWithTheKeyAsXApiKey()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.LumenLabsKey);
        using var app = new TestApp(settings: new Dictionary<string, string> { ["COWORK_ANTHROPIC_API"] = up.BaseUrl });
        var alex = await app.Setup();

        (await alex.AddProvider("anthropic", "Lumen Labs Anthropic", null, ModelProviderBuilders.LumenLabsKey)).EnsureSuccessStatusCode();

        Assert.All(up.Seen, r => Assert.Equal((ModelProviderBuilders.LumenLabsKey, (string?)null), (r.ApiKey, r.Authorization)));
    }

    [Fact]
    public async Task AddModelProvider_WithTheNameOfOneThereIs_IsRefused()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;
        await alex.AddsAnAnthropicCompatibleProvider(up);

        var res = await alex.AddProvider("anthropic-compatible", "own proxy", up.BaseUrl, ModelProviderBuilders.ProxyKey);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    // ---- its key ----

    [Fact]
    public async Task AddModelProvider_KeepsTheKeyOutOfTheEventLog()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        await alex.AddsAnAnthropicCompatibleProvider(up);

        Assert.DoesNotContain(ModelProviderBuilders.ProxyKey, string.Concat(app.Sql().Query<string>("SELECT data FROM events")));
    }

    [Fact]
    public async Task AddModelProvider_KeepsTheKeyEncrypted()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;

        var id = await alex.AddsAnAnthropicCompatibleProvider(up);

        var stored = app.Sql().QueryFirst<(string Value, long Protected)>("SELECT value, protected FROM server_secrets WHERE key=@k", new { k = $"model_provider_{id}" });
        Assert.Equal(1, stored.Protected);
        Assert.DoesNotContain(ModelProviderBuilders.ProxyKey, stored.Value);
    }

    [Fact]
    public async Task ModelsSettings_ShowHowTheKeyEndsAndNeverTheKey()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;
        await alex.AddsAnAnthropicCompatibleProvider(up);

        var settings = await alex.Http.GetStringAsync("/api/settings/models/providers");

        Assert.Contains("\"keyEnding\":\"Hnhv\"", settings);
        Assert.DoesNotContain(ModelProviderBuilders.ProxyKey, settings);
    }

    // ---- check again, edit, remove ----

    [Fact]
    public async Task CheckAgain_OfAProviderWhoseKeyStoppedWorking_SaysSoInTheList()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;
        var id = await alex.AddsAnAnthropicCompatibleProvider(up);
        await up.DisposeAsync();                                   // the proxy went away

        await alex.Http.PostAsync($"/api/settings/models/providers/{id}/check", null);

        var listed = await alex.Provider(id);
        Assert.False(listed.GetProperty("works").GetBoolean());
        Assert.Contains("couldn't be reached", listed.GetProperty("checkError").GetString());
    }

    [Fact]
    public async Task EditModelProvider_WithoutANewKey_KeepsItsKey()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;
        var id = await alex.AddsAnAnthropicCompatibleProvider(up);

        var res = await alex.Http.PutAsJsonAsync($"/api/settings/models/providers/{id}", new { name = "Lumen proxy", baseUrl = up.BaseUrl });

        res.EnsureSuccessStatusCode();
        Assert.Equal(("Lumen proxy", "Hnhv"), ((await alex.Provider(id)).GetProperty("name").GetString(), (await alex.Provider(id)).GetProperty("keyEnding").GetString()));
    }

    [Fact]
    public async Task RemoveModelProvider_ThatNoTeamAgentUses_TakesItAndItsKeyAway()
    {
        await using var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        var (app, alex, _) = await AServer();
        using var _ = app;
        var id = await alex.AddsAnAnthropicCompatibleProvider(up);

        (await alex.Http.DeleteAsync($"/api/settings/models/providers/{id}")).EnsureSuccessStatusCode();

        Assert.Empty(await alex.Providers());
        Assert.Equal(0, app.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM server_secrets WHERE key=@k", new { k = $"model_provider_{id}" }));
    }

    [Fact]
    public async Task RemoveModelProvider_ThatATeamAgentUses_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();

        var res = await w.Alex.Http.DeleteAsync($"/api/settings/models/providers/{ModelProviderProjection.FirstProvider}");

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
    }

    // ---- the one provider from before there were several ----

    [Fact]
    public async Task TheModelSettingFromBeforeThereWereSeveral_IsListedAsTheFirstProvider()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider("sk-or-old-a21c");

        var first = Assert.Single(await w.Alex.Providers());

        Assert.Equal((1L, "openai-compatible", "127.0.0.1", "a21c"),
            (first.GetProperty("id").GetInt64(), first.GetProperty("kind").GetString(), first.GetProperty("name").GetString(), first.GetProperty("keyEnding").GetString()));
    }

    [Fact]
    public async Task ATeamAgentFromBeforeThereWereSeveral_UsesTheFirstProvider()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();

        var agent = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.ResearcherId}");

        Assert.Equal(ModelProviderProjection.FirstProvider, agent.GetProperty("modelProviderId").GetInt64());
    }

    [Fact]
    public async Task ADatabaseFromBeforeThereWereSeveral_HasItsProviderAsTheFirst_AndItsTeamAgentsOnIt()
    {
        string db;
        await using (var w = await TeamAgentWorld.ResearcherInCheckoutApp())
        await using (var up = await w.AModelProvider())
        {
            db = w.App.DbPath;
            await w.Pool.DisposeAsync();
            w.App.Stop();
            AsTheBuildBeforeSeveralProvidersLeftIt(db, up.BaseUrl);
            using var again = new TestApp(existingDb: db);
            using var c = again.Sql();
            Assert.Equal(("openai-compatible", up.BaseUrl), c.QueryFirst<(string, string)>("SELECT kind, base_url FROM model_providers WHERE id=1"));
            Assert.Equal(1L, c.ExecuteScalar<long>("SELECT provider_id FROM agent_models WHERE agent_id=@a", new { a = w.ResearcherId }));
        }
    }

    /// <summary>The database as the build before several providers left it: the setting in two rows, and no tables for providers.</summary>
    static void AsTheBuildBeforeSeveralProvidersLeftIt(string db, string baseUrl)
    {
        using var c = new SqliteConnection($"Data Source={db};Pooling=False");
        c.Open();
        c.Execute(@"DROP TABLE model_providers; DROP TABLE agent_models; DELETE FROM schema_migrations WHERE name LIKE '%.031_model_providers.sql';
                    INSERT OR REPLACE INTO settings VALUES ('model_provider', 'openai-compatible'); INSERT OR REPLACE INTO settings VALUES ('model_base_url', @baseUrl);", new { baseUrl });
    }

    [Fact]
    public async Task ARebuild_GivesTheSameProvidersAndAgentsModels()
    {
        await using var anthropic = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();
        var proxy = await w.Alex.AddsAnAnthropicCompatibleProvider(anthropic);
        await w.MovesTheResearcherTo(proxy, "claude-sonnet-5-5");
        string Snapshot() => JsonSerializer.Serialize(new
        {
            providers = w.App.Sql().Query("SELECT id, kind, name, base_url, works, models, removed FROM model_providers ORDER BY id"),
            agents = w.App.Sql().Query("SELECT * FROM agent_models ORDER BY agent_id"),
        });
        var before = Snapshot();

        Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<IEventStore>(w.App.Services).RebuildProjections();

        Assert.Equal(before, Snapshot());
    }

    // ---- the gateway routes by the thread's agent ----

    [Fact]
    public async Task Gateway_ForwardsATeamAgentsCall_ToItsOwnProviderWithThatProvidersKey()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var first = await w.AModelProvider("sk-first");
        await using var second = await FakeUpstream.Start();
        var id = await w.Alex.AddsAnOpenAiCompatibleProvider(second, "OpenRouter", "sk-second");
        await w.MovesTheResearcherTo(id, "claude-haiku-4.5");
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        (await w.App.ClientWith(spec.ThreadToken).CallModel()).EnsureSuccessStatusCode();

        Assert.Empty(first.Seen);
        Assert.Equal("Bearer sk-second", second.Seen.Last().Authorization);
    }

    [Fact]
    public async Task Gateway_RecordsWhichProviderAnsweredTheCall()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        (await w.App.ClientWith(spec.ThreadToken).CallModel()).EnsureSuccessStatusCode();
        await Wait.Until(() => w.Count("SELECT COUNT(*) FROM events WHERE type='ModelUsageRecorded'") == 1, "the usage");

        Assert.Equal(1L, w.Scalar<long>("SELECT json_extract(data,'$.providerId') FROM events WHERE type='ModelUsageRecorded'"));
    }

    [Fact]
    public async Task ChatCompletions_ForAnAgentWhoseProviderSpeaksOnlyAnthropicsApi_AreRefusedWithWhy()
    {
        await using var anthropic = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var proxy = await w.Alex.AddsAnAnthropicCompatibleProvider(anthropic);
        await w.MovesTheResearcherTo(proxy, "claude-haiku-4-5");
        var (_, spec, box) = await w.ASandboxInATurn(w.Rosa, "@researcher what does roundTax do?");
        await using var _ = box;

        var res = await w.App.ClientWith(spec.ThreadToken).CallModel();

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("Own proxy, doesn't speak OpenAI's chat API", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ATeamAgentMadeBeforeAnyProvider_UsesTheFirstOneAdded()
    {
        await using var anthropic = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var proxy = await w.Alex.AddsAnAnthropicCompatibleProvider(anthropic);

        Assert.Equal(1, (await w.Alex.Provider(proxy)).GetProperty("usedBy").GetInt32());
    }

    [Fact]
    public async Task EditAgent_ToAProviderThatIsNotOnTheServer_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Alex.Http.PutAsJsonAsync($"/api/agents/{w.ResearcherId}", new { harnessCommand = "opencode acp", model = "x", modelProviderId = 42 });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
