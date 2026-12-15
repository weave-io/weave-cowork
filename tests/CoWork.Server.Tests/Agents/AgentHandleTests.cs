using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>An agent's handle names its page in Settings (/settings/agents/&lt;handle&gt;), so a handle that is already a Settings address (New agent's
/// "new") is refused when the agent is made: such an agent's row would open New agent instead of its own page.</summary>
public class AgentHandleTests
{
    static async Task<(TestApp App, Person Alex)> LumenLabs()
    {
        var app = new TestApp();
        return (app, await app.Setup());
    }

    static Task<HttpResponseMessage> MakePersonalAgent(Person who, string handle) =>
        who.Http.PostAsJsonAsync("/api/agents", new { handle, about = "", instructions = "", harnessCommand = "opencode acp", agentFolder = "/home/alex/notes" });

    static async Task<string?> ErrorOf(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>()).TryGetProperty("error", out var e) ? e.GetString() : null;

    [Theory]
    [InlineData("new")]
    [InlineData("@New")]
    public async Task MakeAgent_NamedLikeNewAgentsAddress_IsRefused(string handle)
    {
        var (app, alex) = await LumenLabs();
        using var _ = app;

        var r = await MakePersonalAgent(alex, handle);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task MakeAgent_NamedLikeNewAgentsAddress_SaysWhy()
    {
        var (app, alex) = await LumenLabs();
        using var _ = app;

        var r = await MakePersonalAgent(alex, "new");

        Assert.Equal("@new is the address of New agent in Settings. Pick another name.", await ErrorOf(r));
    }

    [Fact]
    public async Task MakeAgent_WhoseNameOnlyStartsWithNew_IsMade()
    {
        var (app, alex) = await LumenLabs();
        using var _ = app;

        var r = await MakePersonalAgent(alex, "newsdesk");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
