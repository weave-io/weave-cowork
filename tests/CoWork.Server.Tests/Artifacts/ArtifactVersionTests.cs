using System.IO.Compression;
using System.Text.Json;
using Dapper;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Showing the same path again is the artifact's next version: every card shows the latest, the earlier version stays as it was, and the
/// same bytes are kept once. Reading the thread, an agent sees what was shown in it; a version downloads as a zip.</summary>
public class ArtifactVersionTests
{
    static List<JsonElement> Cards(TestApp app) =>
        app.Sql().Query<string>("SELECT meta FROM posts WHERE kind='artifact' ORDER BY id").Select(m => JsonDocument.Parse(m).RootElement).ToList();

    static string Sha(TestApp app, string path, int version) =>
        app.Sql().ExecuteScalar<string>("SELECT sha256 FROM artifact_files WHERE artifact_id=1 AND version=@version AND path=@path", new { version, path })!;

    [Fact]
    public async Task Show_TheSamePathAgain_IsTheNextVersion()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var (text, error) = await ShowPage(t, "<p>50,000 refunds a month: €40</p>");

        Assert.False(error, text);
        Assert.StartsWith("Showing \"Tax APIs compared\" (artifact 1, version 2,", text);
    }

    [Fact]
    public async Task Show_TheSamePathAgain_PostsACardForEachVersion()
    {
        await using var t = await APageShownTwice();

        Assert.Equal(new[] { 1, 2 }, Cards(t.W.App).Select(x => x.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Show_TheSamePathAgain_ShowsTheLatestVersionOnEveryCard()
    {
        await using var t = await APageShownTwice();

        Assert.All(Cards(t.W.App), x => Assert.Equal(2, x.GetProperty("latest").GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task Show_TheSamePathAgain_KeepsOneArtifact()
    {
        await using var t = await APageShownTwice();

        Assert.Equal(1, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM artifacts"));
    }

    [Fact]
    public async Task Show_TheSameBytesInTwoVersions_KeepsThemOnce()
    {
        await using var t = await APageShownTwice();

        Assert.Equal(Sha(t.W.App, "style.css", 1), Sha(t.W.App, "style.css", 2));
    }

    [Fact]
    public async Task ReadChannel_OfAThreadWithArtifacts_SaysEachVersionShown()
    {
        await using var t = await APageShownTwice();

        var (read, _) = await McpCall.Tool(t.W.App, t.Token, "cowork_read_channel", new { threadId = t.Thread });

        Assert.Contains("researcher: (showed “Tax APIs compared” v1, from reports/tax-apis/index.html; artifact 1)", read);
        Assert.Contains("researcher: (showed “Tax APIs compared” v2, from reports/tax-apis/index.html; artifact 1)", read);
    }

    [Fact]
    public async Task Download_OfAVersion_IsNamedForTheArtifactAndVersion()
    {
        await using var t = await APageShownTwice();

        var zip = await t.W.Rosa.Http.GetAsync("/api/artifacts/1/versions/2/download");

        Assert.Equal("tax-apis-compared-v2.zip", zip.Content.Headers.ContentDisposition!.FileName?.Trim('"'));
    }

    [Fact]
    public async Task Download_OfAPage_HoldsThePageAndItsFiles()
    {
        await using var t = await APageShownTwice();

        var zip = await t.W.Rosa.Http.GetAsync("/api/artifacts/1/versions/2/download");

        using var z = new ZipArchive(await zip.Content.ReadAsStreamAsync());
        Assert.Equal(new[] { "img/chart.png", "index.html", "style.css" }, z.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal));
    }
}
