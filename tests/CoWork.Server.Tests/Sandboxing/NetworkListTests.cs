using System.Net;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A project's network list: the hosts its sandboxes may reach. A lead sets it; each entry must be a host.</summary>
public class NetworkListTests
{
    [Fact]
    public async Task NetworkList_ByAContributor_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/network", new { hosts = new[] { "example.com" } });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task NetworkList_WithSomethingThatIsNotAHost_IsABadRequest()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/network", new { hosts = new[] { "not a host" } });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
