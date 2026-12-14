using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The Forge example (examples/canvas-services/forge) is a package an admin installs as it is: a kind drawn by forge-service, whose
/// merge asks whoever answers for the agent and whose comment doesn't.</summary>
public class ExampleForgeTests
{
    [Fact]
    public async Task TheForgeExample_InstallsAsItIs_WithAOneTimeCodeForForgeService()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await Install(w.Alex, ExamplePackages.ZippedService("forge"));

        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        Assert.Equal("forge-service", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("service").GetProperty("name").GetString());
    }

    [Fact]
    public async Task TheForgeExample_DeclaresMergeWithAnAsk_AndComment()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await Check(w.Alex, ExamplePackages.ZippedService("forge"));

        var actions = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("actions").EnumerateArray().Select(a => (a.GetProperty("name").GetString(), a.GetProperty("asks").GetBoolean()));
        Assert.Equal([("merge", true), ("comment", false)], actions);
    }
}
