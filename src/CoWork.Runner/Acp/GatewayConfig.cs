using System.Text.Json.Nodes;

namespace CoWork.Runner.Acp;

/// <summary>
/// Inside a sandbox the harness's only model provider is CoWork's gateway, which takes the thread token as its key (docs/architecture/provisioning.html)
/// and speaks the API of the agent's model provider. For OpenCode that is a provider in its config: `@ai-sdk/openai-compatible` for OpenAI's chat
/// API or `@ai-sdk/anthropic` for Anthropic's messages API (OpenCode 2.4.1 bundles both), with the gateway as `baseURL` and a key that isn't the
/// thread token: the pool host adds the token on its way out (<see cref="ServerForwarder"/>).
/// </summary>
public static class GatewayConfig
{
    public const string Provider = "cowork";

    /// <summary>Writes OpenCode's config for the gateway into <paramref name="configHome"/>/opencode/opencode.json (replacing it: the sandbox's
    /// config is the server's to say). Returns the path.</summary>
    public static string WriteOpenCode(string configHome, string gatewayUrl, string model, string apiKey = ServerForwarder.SandboxCredential, string api = HarnessProfiles.OpenAiChat)
    {
        var dir = Path.Combine(configHome, "opencode");
        Directory.CreateDirectory(dir);
        var cfg = new JsonObject
        {
            ["$schema"] = "https://opencode.ai/config.json",
            ["autoupdate"] = false,
            ["share"] = "disabled",
            ["enabled_providers"] = new JsonArray(Provider),
            ["provider"] = new JsonObject
            {
                [Provider] = new JsonObject
                {
                    ["npm"] = api == HarnessProfiles.AnthropicMessages ? "@ai-sdk/anthropic" : "@ai-sdk/openai-compatible",
                    ["name"] = "CoWork gateway",
                    ["options"] = new JsonObject { ["baseURL"] = gatewayUrl.TrimEnd('/'), ["apiKey"] = apiKey },
                    ["models"] = new JsonObject { [model] = new JsonObject { ["name"] = model, ["tool_call"] = true } },
                },
            },
            ["model"] = $"{Provider}/{model}",
            ["small_model"] = $"{Provider}/{model}",
        };
        var path = Path.Combine(dir, "opencode.json");
        File.WriteAllText(path, cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}
