using System.Text.Json;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Sandboxing;

/// <summary>In a sandbox, OpenCode gets the model gateway as its only model provider, and no thread token: the pool host adds it. Its own memory is off.</summary>
public class GatewayConfigTests : IDisposable
{
    readonly string _home = Path.Combine(Path.GetTempPath(), $"cowork-sb-{Guid.NewGuid():N}");
    public GatewayConfigTests() { Directory.CreateDirectory(_home); }
    public void Dispose() { try { Directory.Delete(_home, recursive: true); } catch { } }

    JsonElement TheConfigWritten() =>
        JsonDocument.Parse(File.ReadAllText(GatewayConfig.WriteOpenCode(_home, "http://host.containers.internal:5884/gateway/v1/", "claude-haiku-4.5"))).RootElement;

    JsonElement TheGatewayProvider() => TheConfigWritten().GetProperty("provider").GetProperty("cowork");

    [Fact]
    public void WriteOpenCode_PicksTheModelThroughTheGateway()
    {
        Assert.Equal("cowork/claude-haiku-4.5", TheConfigWritten().GetProperty("model").GetString());
    }

    [Fact]
    public void WriteOpenCode_EnablesTheGatewayAsTheOnlyModelProvider()
    {
        Assert.Equal(new[] { "cowork" }, TheConfigWritten().GetProperty("enabled_providers").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public void WriteOpenCode_TurnsOpenCodesOwnMemoryOff()
    {
        Assert.False(TheConfigWritten().GetProperty("experimental").GetProperty("home_memory").GetBoolean());
    }

    [Fact]
    public void WriteOpenCode_SpeaksToTheGatewayAsOpenAICompatible()
    {
        Assert.Equal("@ai-sdk/openai-compatible", TheGatewayProvider().GetProperty("npm").GetString());
    }

    [Fact]
    public void WriteOpenCode_PointsAtTheGatewayWithoutATrailingSlash()
    {
        Assert.Equal("http://host.containers.internal:5884/gateway/v1", TheGatewayProvider().GetProperty("options").GetProperty("baseURL").GetString());
    }

    [Fact]
    public void WriteOpenCode_GivesTheKeyThePoolReplacesInsteadOfTheThreadToken()
    {
        Assert.Equal(ServerForwarder.SandboxCredential, TheGatewayProvider().GetProperty("options").GetProperty("apiKey").GetString());
    }

    [Fact]
    public void WriteOpenCode_ListsTheModel()
    {
        Assert.True(TheGatewayProvider().GetProperty("models").TryGetProperty("claude-haiku-4.5", out _));
    }
}
