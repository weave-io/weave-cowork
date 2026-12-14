using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>
/// Harness profiles (docs/build/model-providers.md, PR 3): a team agent runs OpenCode 2.4.1, Claude Code, or its own image. Its harness, its model
/// provider and its model must fit (no translation between Anthropic's and OpenAI's APIs), and its sandbox starts from the profile's template,
/// told the profile and the gateway API it speaks. A team agent from before profiles is OpenCode 2.4.1 on CoWork's template, else its own image.
/// </summary>
public class HarnessProfileTests
{
    /// <summary>Alex moves the researcher to <paramref name="profile"/>, with <paramref name="provider"/> and <paramref name="model"/>.</summary>
    static Task<HttpResponseMessage> Runs(TeamAgentWorld w, string profile, long provider, string model) =>
        w.Alex.Http.PutAsJsonAsync($"/api/agents/{w.ResearcherId}", new { harnessProfile = profile, modelProviderId = provider, model });

    static async Task<(FakeAnthropic Up, long Provider)> AnAnthropicProvider(TeamAgentWorld w)
    {
        var up = await FakeAnthropic.Start(ModelProviderBuilders.ProxyKey);
        return (up, await w.Alex.AddsAnAnthropicCompatibleProvider(up));
    }

    static async Task<string> ErrorOf(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    [Fact]
    public async Task TeamAgent_OnClaudeCode_StartsItsSandboxFromTheClaudeCodeTemplate()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (up, provider) = await AnAnthropicProvider(w);
        await using var _ = up;
        (await Runs(w, "claude-code", provider, "claude-sonnet-5-5")).EnsureSuccessStatusCode();

        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the refund rounding");

        var t = create.Spec.Template;
        Assert.Equal(("cowork-sandbox-claude-code:2.1.341", "claude-agent-acp", "claude-code"), (t.Image, string.Join(' ', t.HarnessCommand), t.Profile));
    }

    [Fact]
    public async Task TeamAgent_OnClaudeCode_TellsItsSandboxToSpeakAnthropicsApiWithItsModel()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (up, provider) = await AnAnthropicProvider(w);
        await using var _ = up;
        (await Runs(w, "claude-code", provider, "claude-sonnet-5-5")).EnsureSuccessStatusCode();

        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the refund rounding");

        Assert.Equal(("anthropic-messages", "claude-sonnet-5-5"), (create.Spec.Template.GatewayApi, create.Spec.Template.Model));
    }

    [Fact]
    public async Task TeamAgent_OnOpenCode_WithAnAnthropicProvider_SpeaksAnthropicsApi()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (up, provider) = await AnAnthropicProvider(w);
        await using var _ = up;
        (await Runs(w, "opencode-2.4.1", provider, "claude-haiku-4-5")).EnsureSuccessStatusCode();

        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the refund rounding");

        Assert.Equal(("opencode-2.4.1", "anthropic-messages", "cowork-sandbox-opencode:2.4.1"), (create.Spec.Template.Profile, create.Spec.Template.GatewayApi, create.Spec.Template.Image));
    }

    [Fact]
    public async Task TeamAgent_OnClaudeCode_WithAProviderThatSpeaksOnlyOpenAisApi_IsRefusedWithWhy()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();

        var res = await Runs(w, "claude-code", ModelProviderProjection.FirstProvider, "claude-haiku-4.5");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("Claude Code 2.1.341 needs a model provider that speaks Anthropic's messages API, and 127.0.0.1 doesn't.", await ErrorOf(res));
    }

    [Fact]
    public async Task TeamAgent_WithAModelItsProviderDidNotList_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (up, provider) = await AnAnthropicProvider(w);
        await using var _ = up;

        var res = await Runs(w, "claude-code", provider, "claude-sonnet-5-6");

        Assert.Equal("Own proxy has no model called claude-sonnet-5-6.", await ErrorOf(res));
    }

    [Fact]
    public async Task TeamAgent_WithAHarnessCoWorkDoesNotKnow_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "reviewer", placement = "pool", model = "claude-haiku-4.5", harnessProfile = "codex" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task TeamAgent_FromBeforeProfiles_OnCoWorksOpenCodeTemplate_IsOpenCode()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var agent = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{w.ResearcherId}");

        Assert.Equal("opencode-2.4.1", agent.GetProperty("harnessProfile").GetString());
    }

    [Fact]
    public async Task TeamAgent_FromBeforeProfiles_OnAnotherImage_IsItsOwnImage()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var made = await w.Alex.Http.PostAsJsonAsync("/api/agents", new { handle = "tinkerer", placement = "pool", harnessCommand = "our-harness acp", image = "lumen/our-harness:3", model = "claude-haiku-4.5" });
        var id = (await made.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("agentId").GetInt64();

        var agent = await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/agents/{id}");

        Assert.Equal(("own-image", "our-harness acp"), (agent.GetProperty("harnessProfile").GetString(), agent.GetProperty("harnessCommand").GetString()));
    }

    [Fact]
    public async Task TeamAgent_FromBeforeProfiles_StartsAsBefore_OnOpenAisApi()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var up = await w.AModelProvider();

        var (_, create) = await w.Ask(w.Rosa, "@researcher look at the refund rounding");

        Assert.Equal(("cowork-sandbox-opencode:2.4.1", "opencode-2.4.1", "openai-chat"), (create.Spec.Template.Image, create.Spec.Template.Profile, create.Spec.Template.GatewayApi));
    }

    [Fact]
    public async Task HarnessProfiles_ListOpenCodeClaudeCodeAndYourOwnImage()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var profiles = await w.Alex.Http.GetFromJsonAsync<JsonElement[]>("/api/agents/harness-profiles");

        Assert.Equal(new[] { "OpenCode 2.4.1", "Claude Code 2.1.341", "Your own image" }, profiles!.Select(p => p.GetProperty("label").GetString()));
    }
}
