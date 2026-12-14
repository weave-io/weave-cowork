namespace CoWork.Server;

/// <summary>What the server knows of one harness a team agent can run (Agents): its name, its sandbox template (the image a pool starts, the
/// command the runner inside starts) and the gateway APIs it speaks. How to point the harness at the gateway is the runner's (rule 1).</summary>
/// <param name="Harness">The harness's name without its version, as a reply says what answered it ("Claude Code"); none for your own image.</param>
/// <param name="OwnImage">"Your own image": the admin gives the image and the harness command, and it speaks OpenAI's chat API, as before.</param>
public sealed record HarnessProfile(string Id, string Label, string? Harness, string Image, string[] Command, string[] Apis, bool OwnImage = false);

/// <summary>
/// The built-in harness profiles (decided 14 December 2026, mockups/cowork/model-providers.html step 7): OpenCode 2.4.1 (any model provider), Claude
/// Code (providers that speak Anthropic's messages API), and "Your own image". One sandbox template per harness. A team agent from before profiles
/// is OpenCode 2.4.1 when it runs CoWork's OpenCode template, and "Your own image" otherwise.
/// </summary>
public static class HarnessProfiles
{
    public const string OpenCode = "opencode-2.4.1", ClaudeCode = "claude-code", OwnImage = "own-image";
    /// <summary>The Claude Code the template pins: @agentclientprotocol/claude-agent-acp 0.117.1 brings Claude Code 2.1.341.</summary>
    public const string ClaudeCodeVersion = "2.1.341";

    public static readonly HarnessProfile[] All =
    [
        new(OpenCode, "OpenCode 2.4.1", "OpenCode", Sandboxes.DefaultImage, ["opencode", "acp"], [GatewayApis.OpenAiChat, GatewayApis.AnthropicMessages]),
        new(ClaudeCode, $"Claude Code {ClaudeCodeVersion}", "Claude Code", $"cowork-sandbox-claude-code:{ClaudeCodeVersion}", ["claude-agent-acp"], [GatewayApis.AnthropicMessages]),
        new(OwnImage, "Your own image", null, "", [], [GatewayApis.OpenAiChat], OwnImage: true),
    ];

    public static HarnessProfile? Find(string? id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>The agent's profile: the one it was given, or for an agent from before profiles, the one its image says.</summary>
    public static HarnessProfile Of(string? stored, string? image) =>
        Find(stored) ?? Find(image is null || image.StartsWith("cowork-sandbox-opencode") ? OpenCode : OwnImage)!;

    /// <summary>The gateway API a sandbox of <paramref name="profile"/> speaks with a provider serving <paramref name="served"/>: the first the
    /// profile speaks that the provider serves (no translation between them), or none.</summary>
    public static string? ApiWith(HarnessProfile profile, IEnumerable<string> served) => profile.Apis.FirstOrDefault(served.Contains);
}
