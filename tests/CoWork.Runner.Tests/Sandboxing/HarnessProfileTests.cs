using System.Text.Json;
using CoWork.Contracts;
using CoWork.Runner.Acp;
using CoWork.Runner.Tests.Support;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>
/// In a sandbox, the runner points the agent's harness at the gateway by its harness profile (the server names it; how stays in the runner):
/// Claude Code through its environment, with a token the pool host replaces, the agent's model for its small model too, and no traffic of its
/// own; OpenCode through its config, in the API the agent's model provider speaks. Either way with the harness's own memory off.
/// </summary>
public class HarnessProfileTests : IDisposable
{
    const string Server = "http://127.0.0.1:3129", Model = "claude-sonnet-5-5";
    readonly string _dir = Path.Combine(Path.GetTempPath(), $"cowork-sb-{Guid.NewGuid():N}");
    public HarnessProfileTests() { Directory.CreateDirectory(_dir); }
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { } }

    string ConfigHome => Path.Combine(_dir, "home", ".config");

    HarnessSetup AClaudeCodeSandbox() =>
        HarnessProfiles.ForGateway(HarnessProfiles.ClaudeCode, HarnessProfiles.AnthropicMessages, Server, Model, ServerForwarder.SandboxCredential, ServerForwarder.SandboxCredential, ConfigHome);

    /// <summary>A turn in a Claude Code sandbox whose (fake) harness says what it was given in <paramref name="names"/>.</summary>
    async Task<string> WhatTheHarnessWasGiven(params string[] names)
    {
        var workspace = Path.Combine(_dir, "work", "repo");
        Directory.CreateDirectory(workspace);
        var sink = new RecordingSink();
        await using var adapter = new AcpAdapter(sink, new SessionStore(Path.Combine(_dir, "sessions.json")), Path.Combine(_dir, "runner"),
            sandboxWorkspace: workspace, harnessEnv: AClaudeCodeSandbox().Env);
        var ws = new ThreadWorkspace(3, "app", "repository", "/srv/git/checkout-app.git", "main", null, "cowork/refund-rounding-42");
        await sink.Turn(adapter, new DeliverMessage(1, 42, 7, "reviewer", "", FakeHarness.Command(), "", "ENV:" + string.Join(',', names), false, 9, ws));
        return sink.Said(42);
    }

    [Fact]
    public async Task ClaudeCode_InASandbox_ReachesTheGatewayThroughTheServerSocket()
    {
        var said = await WhatTheHarnessWasGiven("ANTHROPIC_BASE_URL");

        Assert.Contains("ANTHROPIC_BASE_URL=http://127.0.0.1:3129/gateway", said);
    }

    [Fact]
    public async Task ClaudeCode_InASandbox_SendsTheTokenThePoolHostReplaces_NotTheThreadToken()
    {
        var said = await WhatTheHarnessWasGiven("ANTHROPIC_AUTH_TOKEN");

        Assert.Contains("ANTHROPIC_AUTH_TOKEN=" + ServerForwarder.SandboxCredential, said);
    }

    [Fact]
    public async Task ClaudeCode_InASandbox_UsesTheAgentsModelForItsSmallModelToo()
    {
        var said = await WhatTheHarnessWasGiven("ANTHROPIC_MODEL", "ANTHROPIC_DEFAULT_HAIKU_MODEL");

        Assert.Contains($"ANTHROPIC_MODEL={Model} ANTHROPIC_DEFAULT_HAIKU_MODEL={Model}", said);
    }

    [Fact]
    public async Task ClaudeCode_InASandbox_DoesNotUpdateItselfOrCallHome()
    {
        var said = await WhatTheHarnessWasGiven("DISABLE_AUTOUPDATER", "CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC");

        Assert.Contains("DISABLE_AUTOUPDATER=1 CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC=1", said);
    }

    [Fact]
    public async Task ClaudeCode_InASandbox_HasItsAutoMemoryOff()
    {
        var said = await WhatTheHarnessWasGiven("CLAUDE_CODE_DISABLE_AUTO_MEMORY");

        Assert.Contains("CLAUDE_CODE_DISABLE_AUTO_MEMORY=1", said);
    }

    [Fact]
    public void ClaudeCode_InASandbox_WritesNoOpenCodeConfig()
    {
        AClaudeCodeSandbox();

        Assert.False(File.Exists(Path.Combine(ConfigHome, "opencode", "opencode.json")));
    }

    [Fact]
    public void OpenCode_WithAProviderThatSpeaksAnthropicsApi_TalksToTheGatewayAsAnthropic()
    {
        HarnessProfiles.ForGateway(HarnessProfiles.OpenCode, HarnessProfiles.AnthropicMessages, Server, Model, ServerForwarder.SandboxCredential, ServerForwarder.SandboxCredential, ConfigHome);

        var provider = JsonDocument.Parse(File.ReadAllText(Path.Combine(ConfigHome, "opencode", "opencode.json"))).RootElement.GetProperty("provider").GetProperty("cowork");
        Assert.Equal(("@ai-sdk/anthropic", "http://127.0.0.1:3129/gateway/v1"), (provider.GetProperty("npm").GetString(), provider.GetProperty("options").GetProperty("baseURL").GetString()));
    }

    [Fact]
    public void ASandboxFromAServerBeforeProfiles_GetsOpenCodeOnOpenAisApi()
    {
        var setup = HarnessProfiles.ForGateway(null, null, Server, Model, ServerForwarder.SandboxCredential, ServerForwarder.SandboxCredential, ConfigHome);

        var provider = JsonDocument.Parse(File.ReadAllText(Path.Combine(ConfigHome, "opencode", "opencode.json"))).RootElement.GetProperty("provider").GetProperty("cowork");
        Assert.Equal("@ai-sdk/openai-compatible", provider.GetProperty("npm").GetString());
        Assert.Empty(setup.Env);
    }
}
