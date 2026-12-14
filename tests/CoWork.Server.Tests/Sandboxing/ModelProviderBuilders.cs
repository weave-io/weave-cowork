using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>Server settings → Models, as tests drive it: adding, editing and checking model providers through the API.</summary>
public static class ModelProviderBuilders
{
    public const string LumenLabsKey = "sk-ant-lumen-labs-3f9a", ProxyKey = "sk-proxy-own-Hnhv";

    /// <summary><paramref name="admin"/> adds a provider; the answer as it came (200 with the provider, 422 when its check failed).</summary>
    public static Task<HttpResponseMessage> AddProvider(this Person admin, string kind, string name, string? baseUrl, string? apiKey) =>
        admin.Http.PostAsJsonAsync("/api/settings/models/providers", new { kind, name, baseUrl, apiKey });

    /// <summary><paramref name="admin"/> adds <paramref name="up"/> as an Anthropic-compatible address that works; its id.</summary>
    public static async Task<long> AddsAnAnthropicCompatibleProvider(this Person admin, FakeAnthropic up, string name = "Own proxy", string key = ProxyKey)
    {
        var res = await admin.AddProvider("anthropic-compatible", name, up.BaseUrl, key);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();
    }

    /// <summary><paramref name="admin"/> adds <paramref name="up"/> as an OpenAI-compatible address that works; its id.</summary>
    public static async Task<long> AddsAnOpenAiCompatibleProvider(this Person admin, FakeUpstream up, string name, string key)
    {
        var res = await admin.AddProvider("openai-compatible", name, up.BaseUrl, key);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("provider").GetProperty("id").GetInt64();
    }

    /// <summary>Server settings → Models as <paramref name="admin"/> reads it.</summary>
    public static async Task<JsonElement[]> Providers(this Person admin) =>
        (await admin.Http.GetFromJsonAsync<JsonElement>("/api/settings/models/providers")).GetProperty("providers").EnumerateArray().ToArray();

    public static async Task<JsonElement> Provider(this Person admin, long id) => (await admin.Providers()).Single(p => p.GetProperty("id").GetInt64() == id);

    /// <summary>Alex moves the researcher to another model provider.</summary>
    public static async Task MovesTheResearcherTo(this TeamAgentWorld w, long provider, string model)
    {
        var res = await w.Alex.Http.PutAsJsonAsync($"/api/agents/{w.ResearcherId}", new { harnessCommand = "opencode acp", model, modelProviderId = provider });
        res.EnsureSuccessStatusCode();
    }
}
