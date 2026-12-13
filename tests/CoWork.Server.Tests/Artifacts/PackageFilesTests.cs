using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.PlanThread;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Package files: a frame kind's page and its own files at a short-lived signed address on the artifact origin, with the same page
/// sandbox as an artifact's page, and the canvas SDK in the page before anything the package loads. A forged or expired address is a 404.</summary>
public class PackageFilesTests
{
    /// <summary>A browser frame: no cookies, the address alone opens it.</summary>
    static HttpClient AFrame(ResearcherThread t) => t.W.App.CreateClient();

    static async Task<(ResearcherThread T, string Url)> ThePlansFrame()
    {
        var t = await AQ1LaunchPlanInRosasThread();
        return (t, (await Canvas(t.W.Rosa)).GetProperty("frame").GetString()!);
    }

    [Fact]
    public async Task Frame_IsSignedForThePackageAndItsVersion()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        Assert.Matches(@"^/a/canvas/plan~1\.0\.0~\d+~[\w-]{32}/index\.html$", url);
    }

    [Fact]
    public async Task Frame_OpensWithoutASignInWithThePageSandbox()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        var page = await AFrame(t).GetAsync(url);

        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("connect-src 'none'", csp);
        Assert.EndsWith("sandbox allow-scripts", csp);
    }

    [Fact]
    public async Task Frame_HasTheCanvasSdkBeforeThePackagesOwnFiles()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        var html = await AFrame(t).GetStringAsync(url);

        Assert.True(html.IndexOf("data-cowork=\"canvas-sdk\"", StringComparison.Ordinal) is var sdk and > 0 && sdk < html.IndexOf("plan.css", StringComparison.Ordinal), html[..Math.Min(400, html.Length)]);
    }

    [Fact]
    public async Task Frame_ServesThePackagesOwnFilesBesideIt()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        var script = await AFrame(t).GetAsync(url.Replace("index.html", "plan.js"));

        Assert.Equal((HttpStatusCode.OK, "text/javascript"), (script.StatusCode, script.Content.Headers.ContentType!.MediaType));
    }

    [Fact]
    public async Task Frame_AForgedSignature_IsNotFound()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        var forged = System.Text.RegularExpressions.Regex.Replace(url, @"~[\w-]{32}/", "~" + new string('A', 32) + "/");

        Assert.Equal(HttpStatusCode.NotFound, (await AFrame(t).GetAsync(forged)).StatusCode);
    }

    [Fact]
    public async Task Frame_AnExpiredAddress_IsNotFound()
    {
        await using var t = await AQ1LaunchPlanInRosasThread();
        var signer = t.W.App.Services.GetRequiredService<ArtifactSigner>();

        var old = $"/a/canvas/{signer.PackageToken("plan", "1.0.0", DateTimeOffset.UtcNow.AddHours(-1))}/index.html";

        Assert.Equal(HttpStatusCode.NotFound, (await AFrame(t).GetAsync(old)).StatusCode);
    }

    [Fact]
    public async Task Frame_AFileThatIsntInThePackage_IsNotFound()
    {
        var (t, url) = await ThePlansFrame();
        await using var _ = t;

        Assert.Equal(HttpStatusCode.NotFound, (await AFrame(t).GetAsync(url.Replace("index.html", "../../etc/passwd"))).StatusCode);
    }

    [Fact]
    public void WithSdk_APageWithAHead_PutsItFirstInTheHead()
    {
        var page = System.Text.Encoding.UTF8.GetString(CanvasFrames.WithSdk("<!doctype html><html><head lang=en><title>Plan</title></head></html>"u8.ToArray()));

        Assert.StartsWith("<!doctype html><html><head lang=en><script data-cowork=\"canvas-sdk\">", page);
    }
}
