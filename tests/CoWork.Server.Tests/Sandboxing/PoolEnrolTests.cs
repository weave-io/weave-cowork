using System.Net;
using System.Net.Http.Json;
using CoWork.Contracts;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>A pool enrols with a one-time code that only an admin can make.</summary>
public class PoolEnrolTests
{
    [Fact]
    public async Task NewPoolCode_ByAPersonWhoIsNotAdmin_IsForbidden()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Http.PostAsJsonAsync("/api/pools", new { });

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Enrol_WithACodeTheServerDidNotGive_IsABadRequest()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.App.CreateClient().PostAsJsonAsync("/api/pools/enrol", new PoolEnrolRequest("AAAA-BBBB", "x", 1, 100));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
