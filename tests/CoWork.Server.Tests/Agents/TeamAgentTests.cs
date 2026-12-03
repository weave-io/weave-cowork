using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents;

/// <summary>A team agent is made by an admin (it spends the server's model access) and is available while a pool is online.</summary>
public class TeamAgentTests
{
    [Fact]
    public async Task CreateTeamAgent_ByAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PostAsJsonAsync("/api/agents", new { handle = "sneaky", harnessCommand = "opencode acp", placement = "pool", model = "x" });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task MemberList_WhileAPoolIsOnline_ShowsTheTeamAgentOnAPoolOnlineWithItsModel()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var boot = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        var m = boot.GetProperty("members").EnumerateArray().First(x => x.GetProperty("handle").GetString() == "researcher");
        Assert.Equal(("pool", true, "claude-haiku-4.5"), (m.GetProperty("placement").GetString(), m.GetProperty("online").GetBoolean(), m.GetProperty("model").GetString()));
    }
}
