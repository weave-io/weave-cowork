using System.Net;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>With an artifact origin set (COWORK_ARTIFACT_ORIGIN), artifact addresses are on that host only, and only the app (COWORK_APP_ORIGIN)
/// may frame them.</summary>
public class ArtifactOriginTests
{
    /// <summary>A server with artifacts on https://artifacts.cowork.example and the app on https://cowork.lumen.example, where researcher has
    /// shown the page in Rosa's thread. Returns the thread and the page's address.</summary>
    static async Task<(ResearcherThread T, string Url)> APageShownWithAnArtifactOrigin()
    {
        Environment.SetEnvironmentVariable("COWORK_ARTIFACT_ORIGIN", "https://artifacts.cowork.example");
        Environment.SetEnvironmentVariable("COWORK_APP_ORIGIN", "https://cowork.lumen.example");
        TeamAgentWorld w;
        try { w = await TeamAgentWorld.ResearcherInCheckoutApp(); }
        finally { Environment.SetEnvironmentVariable("COWORK_ARTIFACT_ORIGIN", null); Environment.SetEnvironmentVariable("COWORK_APP_ORIGIN", null); }
        var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher a report", w);
        await ShowPage(t);
        return (t, await AddressOf(t, 1));
    }

    static Task<HttpResponseMessage> GetOnTheArtifactHost(ResearcherThread t, string url)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, new Uri(url).PathAndQuery);
        req.Headers.Host = "artifacts.cowork.example";
        return t.W.App.CreateClient().SendAsync(req);
    }

    [Fact]
    public async Task Address_WithAnArtifactOrigin_IsOnThatHost()
    {
        var (t, url) = await APageShownWithAnArtifactOrigin();
        await using var _ = t;

        Assert.StartsWith("https://artifacts.cowork.example/a/1-1-", url);
    }

    [Fact]
    public async Task Address_WithAnArtifactOrigin_IsNotFoundOnTheAppsOwnHost()
    {
        var (t, url) = await APageShownWithAnArtifactOrigin();
        await using var _ = t;

        var r = await t.W.App.CreateClient().GetAsync(new Uri(url).PathAndQuery);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Address_WithAnArtifactOrigin_OpensOnThatHost()
    {
        var (t, url) = await APageShownWithAnArtifactOrigin();
        await using var _ = t;

        var r = await GetOnTheArtifactHost(t, url);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task Address_WithAnArtifactOrigin_MayBeFramedOnlyByTheApp()
    {
        var (t, url) = await APageShownWithAnArtifactOrigin();
        await using var _ = t;

        var r = await GetOnTheArtifactHost(t, url);

        Assert.Contains("frame-ancestors https://cowork.lumen.example;", r.Headers.GetValues("Content-Security-Policy").Single());
    }
}
