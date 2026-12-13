using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>What CoWork gives every page an agent shows: the font kit at /a/fonts/, and the script that makes a page's own prefers-color-scheme
/// rules follow the theme chosen in CoWork.</summary>
public class PageKitTests
{
    static string WithScheme(string html) => Encoding.UTF8.GetString(PageKit.WithScheme(Encoding.UTF8.GetBytes(html)));

    const string SchemeScriptStart = "<script data-cowork=\"scheme\">";

    [Fact]
    public void WithScheme_PutsTheScriptJustBeforeTheLastBodyClose()
    {
        var page = WithScheme("<html><body><p>a</body> in text</p></BODY></html>");

        var at = page.IndexOf(SchemeScriptStart, StringComparison.Ordinal);
        Assert.True(at > page.IndexOf("in text", StringComparison.Ordinal) && at < page.IndexOf("</BODY>", StringComparison.Ordinal));
        Assert.EndsWith("</script>\n</BODY></html>", page);
    }

    [Fact]
    public void WithScheme_OfAPageWithoutABodyClose_PutsTheScriptAtTheEnd()
    {
        var page = WithScheme("<p>no body</p>");

        Assert.StartsWith("<p>no body</p>" + SchemeScriptStart, page);
    }

    /// <summary>The script is ASCII and nothing is re-encoded.</summary>
    [Fact]
    public void WithScheme_OfAPageInAnotherEncoding_KeepsItsBytes()
    {
        var latin1 = new byte[] { 0x3C, 0x70, 0x3E, 0xE9, 0x3C, 0x2F, 0x62, 0x6F, 0x64, 0x79, 0x3E };   // <p>é</body> in ISO-8859-1

        var page = PageKit.WithScheme(latin1);

        Assert.Equal(latin1[..4], page[..4]);
    }

    /// <summary>A page's frame has an opaque origin, so its own style sheets are cross-origin to it; loaded with CORS, the scheme script can read
    /// their prefers-color-scheme rules.</summary>
    [Theory]
    [InlineData("<link rel=stylesheet href=style.css>", "<link crossorigin=\"anonymous\" rel=stylesheet href=style.css>")]
    [InlineData("<LINK href='a.css' REL=\"Stylesheet\"/>", "<LINK crossorigin=\"anonymous\" href='a.css' REL=\"Stylesheet\"/>")]
    [InlineData("<link\n  rel=\"alternate stylesheet\" href=b.css>", "<link crossorigin=\"anonymous\"\n  rel=\"alternate stylesheet\" href=b.css>")]
    public void WithScheme_LoadsThePagesStyleSheetsWithCors(string link, string loaded)
    {
        var page = WithScheme($"<head>{link}</head><body></body>");

        Assert.StartsWith($"<head>{loaded}</head>", page);
    }

    [Theory]
    [InlineData("<link rel=stylesheet crossorigin=use-credentials href=style.css>")]
    [InlineData("<link rel=stylesheet crossorigin href=style.css>")]
    [InlineData("<link rel=icon href=icon.png>")]
    [InlineData("<link rel=preload href=style.css as=style>")]
    [InlineData("<linker rel=stylesheet>")]
    public void WithScheme_LeavesOtherLinksAsTheyAre(string link)
    {
        var page = WithScheme($"<head>{link}</head><body></body>");

        Assert.StartsWith($"<head>{link}</head>", page);
    }

    [Fact]
    public void SchemeScript_IsAscii()
    {
        Assert.True(PageKit.SchemeScript.All(c => c < 128));
    }

    /// <summary>CoWork passes its theme in the frame's address, so the script listens for it to change.</summary>
    [Fact]
    public void SchemeScript_FollowsTheThemeInTheAddress()
    {
        Assert.Contains("hashchange", PageKit.SchemeScript);
    }

    static async Task<(TestApp App, HttpResponseMessage Css)> TheFontKitsStylesheet()
    {
        var app = new TestApp();
        return (app, await app.CreateClient().GetAsync("/a/fonts/fonts.css"));
    }

    [Fact]
    public async Task FontKitStylesheet_IsServedAsCssToAnyOrigin()
    {
        var (app, css) = await TheFontKitsStylesheet();
        await using var _ = app;

        Assert.Equal((HttpStatusCode.OK, "text/css", "*"), (css.StatusCode, css.Content.Headers.ContentType!.MediaType, css.Headers.GetValues("Access-Control-Allow-Origin").Single()));
    }

    [Theory]
    [InlineData("Fraunces")]
    [InlineData("Instrument Serif")]
    [InlineData("Source Serif 4")]
    [InlineData("IBM Plex Sans")]
    [InlineData("Bricolage Grotesque")]
    [InlineData("IBM Plex Mono")]
    public async Task FontKitStylesheet_DefinesTheFamily(string family)
    {
        var (app, css) = await TheFontKitsStylesheet();
        await using var _ = app;

        Assert.Contains($"font-family: \"{family}\"", await css.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FontKitStylesheet_NamesTheKitsFiles()
    {
        var (app, css) = await TheFontKitsStylesheet();
        await using var _ = app;

        var files = Regex.Matches(await css.Content.ReadAsStringAsync(), @"url\(([^)]+)\)").Select(m => m.Groups[1].Value);

        Assert.Equal(TheKitsFiles, files.Order(StringComparer.Ordinal));
    }

    public static IEnumerable<object[]> FontFiles => TheKitsFiles.Select(f => new object[] { f });

    static readonly string[] TheKitsFiles =
    {
        "bricolage-grotesque-400-normal.woff2", "bricolage-grotesque-700-normal.woff2", "fraunces-400-normal.woff2", "fraunces-600-normal.woff2",
        "ibm-plex-mono-400-normal.woff2", "ibm-plex-mono-500-normal.woff2", "ibm-plex-sans-400-normal.woff2", "ibm-plex-sans-600-normal.woff2",
        "instrument-serif-400-italic.woff2", "instrument-serif-400-normal.woff2", "source-serif-4-400-italic.woff2", "source-serif-4-400-normal.woff2",
        "source-serif-4-600-normal.woff2",
    };

    [Theory]
    [MemberData(nameof(FontFiles))]
    public async Task FontKitFile_IsServedAsWoff2ToAnyOrigin(string file)
    {
        await using var app = new TestApp();

        var r = await app.CreateClient().GetAsync("/a/fonts/" + file);

        Assert.Equal((HttpStatusCode.OK, "font/woff2", "*"), (r.StatusCode, r.Content.Headers.ContentType!.MediaType, r.Headers.GetValues("Access-Control-Allow-Origin").Single()));
        Assert.Equal("wOF2", Encoding.ASCII.GetString((await r.Content.ReadAsByteArrayAsync())[..4]));
    }

    /// <summary>Only the kit's own files are there: the scheme script isn't served from it.</summary>
    [Theory]
    [InlineData("missing.woff2")]
    [InlineData("scheme.js")]
    public async Task FontKitFile_NotInTheKit_IsNotFound(string file)
    {
        await using var app = new TestApp();

        var r = await app.CreateClient().GetAsync("/a/fonts/" + file);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }
}
