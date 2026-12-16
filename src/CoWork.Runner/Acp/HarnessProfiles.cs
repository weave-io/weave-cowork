namespace CoWork.Runner.Acp;

/// <summary>What pointing a harness at the gateway gave it: the environment its process gets, and a line for the log.</summary>
public sealed record HarnessSetup(IReadOnlyDictionary<string, string> Env, string Description);

/// <summary>
/// Pointing a harness at the gateway, by its harness profile (docs/build/model-providers.md). The server names a team agent's profile and the
/// gateway API its sandbox uses; how each harness is pointed there stays here (rule 1): OpenCode gets its config with the gateway as its only
/// model provider (OpenAI's chat API or Anthropic's messages API, whichever the agent's provider speaks); Claude Code gets its environment, its
/// base URL at the gateway and a token the pool host replaces with the thread token, its models set to the agent's, and no traffic of its own.
///
/// Either way the harness's own memory is off (Memory: "the harnesses' own memory", ideas/memory): CoWork's memory is the one people can see, undo and keep private, so a
/// harness may not keep a second one of its own in a sandbox. Claude Code: CLAUDE_CODE_DISABLE_AUTO_MEMORY (checked with 2.1.341, 16 December
/// 2026: its system prompt then has no "# Memory" section and no memory folder under ~/.claude/projects). OpenCode: see
/// <see cref="GatewayConfig.WriteOpenCode"/>.
/// </summary>
public static class HarnessProfiles
{
    public const string OpenCode = "opencode-2.4.1", ClaudeCode = "claude-code", OwnImage = "own-image";
    public const string AnthropicMessages = "anthropic-messages", OpenAiChat = "openai-chat";

    /// <param name="profile">The agent's profile; none from a server before profiles (OpenCode, as then).</param>
    /// <param name="api">The gateway API the sandbox uses; none from a server before profiles (OpenAI's chat API, as then).</param>
    /// <param name="server">The server as the sandbox reaches it (the pool's server.sock on 127.0.0.1:3129).</param>
    /// <param name="token">What the runner sends as its token, which the pool host replaces (or, from an older pool, the thread token).</param>
    /// <param name="modelKey">What OpenCode's config gives as its key (the same, or OpenCode's reference to the variable holding it).</param>
    public static HarnessSetup ForGateway(string? profile, string? api, string server, string model, string token, string modelKey, string configHome)
    {
        server = server.TrimEnd('/');
        if (profile == ClaudeCode)
            return new HarnessSetup(new Dictionary<string, string>
            {
                ["ANTHROPIC_BASE_URL"] = server + "/gateway",
                ["ANTHROPIC_AUTH_TOKEN"] = token,
                ["ANTHROPIC_MODEL"] = model,
                // its small model, for background work, is the agent's model too: the provider may serve no other
                ["ANTHROPIC_DEFAULT_HAIKU_MODEL"] = model,
                ["ANTHROPIC_SMALL_FAST_MODEL"] = model,
                ["DISABLE_AUTOUPDATER"] = "1",
                ["CLAUDE_CODE_DISABLE_NONESSENTIAL_TRAFFIC"] = "1",
                ["DISABLE_TELEMETRY"] = "1",
                ["DISABLE_ERROR_REPORTING"] = "1",
                // no auto memory: nothing it remembers by itself outlives the thread or reaches another (CoWork's memory is the only one)
                ["CLAUDE_CODE_DISABLE_AUTO_MEMORY"] = "1",
            }, $"Claude Code, {model} through {server}/gateway");
        var path = GatewayConfig.WriteOpenCode(configHome, server + "/gateway/v1", model, modelKey, api ?? OpenAiChat);
        return new HarnessSetup(new Dictionary<string, string>(), $"{model} through {path}");
    }
}
