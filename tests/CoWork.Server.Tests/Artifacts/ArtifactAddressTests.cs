using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>An artifact version's address: signed and short-lived, it opens without a sign-in (the frame has no cookies) and serves the page
/// with a policy that keeps it away from CoWork. A forged or expired address is a 404.</summary>
public class ArtifactAddressTests
{
    /// <summary>A browser frame: no cookies, the address alone opens it.</summary>
    static HttpClient AFrame(ResearcherThread t) => t.W.App.CreateClient();

    static async Task<(ResearcherThread T, string Url)> AShownPagesAddress()
    {
        var (t, _) = await APageShownInRosasThread();
        return (t, await AddressOf(t, 1));
    }

    /// <summary>Where the files beside version 1 of the page are.</summary>
    static async Task<string> BaseOf(ResearcherThread t) =>
        (await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1")).GetProperty("versions")[0].GetProperty("base").GetString()!;

    [Fact]
    public async Task Address_IsSignedForTheArtifactAndVersion()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        Assert.Matches(@"^/a/1-1-\d+-[\w-]{32}/index\.html$", url);
    }

    [Fact]
    public async Task Address_OpensWithoutASignIn()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var page = await AFrame(t).GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }

    [Fact]
    public async Task Address_OfAPage_ServesItAsHtml()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var page = await AFrame(t).GetAsync(url);

        Assert.Equal("text/html", page.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Address_ServesThePageWithAPolicyThatKeepsItAwayFromCowork()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var page = await AFrame(t).GetAsync(url);

        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("connect-src 'none'", csp);
        Assert.Contains("frame-ancestors 'self'", csp);
        Assert.EndsWith("sandbox allow-scripts", csp);
    }

    [Fact]
    public async Task Address_ServesThePageWithNoSniffing()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var page = await AFrame(t).GetAsync(url);

        Assert.Equal("nosniff", page.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task Address_ServesThePagesContent()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var served = await AFrame(t).GetStringAsync(url);

        Assert.Contains("Tax APIs</h1>", served);
    }

    /// <summary>The page gets the script that follows CoWork's light or dark, just before its body closes.</summary>
    [Fact]
    public async Task Address_OfAPage_AddsTheSchemeScriptJustBeforeItsBodyCloses()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var served = await AFrame(t).GetStringAsync(url);

        Assert.Contains("<img src=img/chart.png><script data-cowork=\"scheme\">", served);
        Assert.EndsWith("</script>\n</body></html>", served);
    }

    /// <summary>The page's other files don't get the scheme script.</summary>
    [Fact]
    public async Task Address_OfAFileBesideThePage_ServesItAsItIsWithItsType()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var css = await AFrame(t).GetAsync(await BaseOf(t) + "style.css");

        Assert.Equal(("text/css", "h1{color:teal}"), (css.Content.Headers.ContentType!.MediaType, await css.Content.ReadAsStringAsync()));
    }

    /// <summary>The page's frame has an opaque origin, so its own style sheets are cross-origin to it: the scheme script can read their rules only
    /// when they're loaded with CORS.</summary>
    [Fact]
    public async Task Address_OfAStyleSheetBesideThePage_IsServedToAnyOrigin()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var css = await AFrame(t).GetAsync(await BaseOf(t) + "style.css");

        Assert.Equal("*", css.Headers.GetValues("Access-Control-Allow-Origin").Single());
    }

    [Fact]
    public async Task Address_OfAPage_LoadsItsStyleSheetsWithCors()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var served = await AFrame(t).GetStringAsync(url);

        Assert.Contains("<link crossorigin=\"anonymous\" rel=stylesheet href=style.css>", served);
    }

    /// <summary>Only style sheets are served to any origin: the page's other files stay as they were.</summary>
    [Fact]
    public async Task Address_OfAnImageBesideThePage_IsNotServedToOtherOrigins()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var png = await AFrame(t).GetAsync(await BaseOf(t) + "img/chart.png");

        Assert.False(png.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Address_OfAnImageBesideThePage_ServesIt()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var png = await AFrame(t).GetAsync(await BaseOf(t) + "img/chart.png");

        Assert.Equal(HttpStatusCode.OK, png.StatusCode);
    }

    [Fact]
    public async Task Address_OfAFileNotInTheVersion_IsNotFound()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var r = await AFrame(t).GetAsync(await BaseOf(t) + "nothing.js");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Address_Forged_IsNotFound()
    {
        var (t, url) = await AShownPagesAddress();
        await using var _ = t;

        var r = await AFrame(t).GetAsync(url.Replace("/a/1-1-", "/a/1-2-"));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Signer_OfATokenPastItsTime_VerifiesNothing()
    {
        var (t, _) = await AShownPagesAddress();
        await using var __ = t;
        var signer = t.W.App.Services.GetRequiredService<ArtifactSigner>();

        var old = signer.Token(1, 1, DateTimeOffset.UtcNow.AddHours(-2));

        Assert.Null(signer.Verify(old));
    }

    [Fact]
    public async Task Address_Expired_IsNotFound()
    {
        var (t, _) = await AShownPagesAddress();
        await using var __ = t;
        var old = t.W.App.Services.GetRequiredService<ArtifactSigner>().Token(1, 1, DateTimeOffset.UtcNow.AddHours(-2));

        var r = await AFrame(t).GetAsync($"/a/{old}/index.html");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Address_OfEachVersion_ServesThatVersion()
    {
        await using var t = await APageShownTwice();

        var v2 = await AFrame(t).GetStringAsync(await AddressOf(t, 2));
        var v1 = await AFrame(t).GetStringAsync(await AddressOf(t, 1));

        Assert.Contains("50,000 refunds", v2);
        Assert.DoesNotContain("50,000 refunds", v1);
    }

    /// <summary>A CSV is data on its signed address: never a page.</summary>
    [Fact]
    public async Task Address_OfACsv_ServesItAsPlainText()
    {
        await using var t = await ReviewerThread.AlexAsksForATable();
        await t.ShowTheProvidersCsv();
        var a = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");

        var served = await t.W.App.CreateClient().GetAsync(a.GetProperty("versions")[0].GetProperty("url").GetString());

        Assert.Equal("text/plain", served.Content.Headers.ContentType!.MediaType);
    }
}
