using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>The app's view of an artifact: people who see the channel get it, its versions and its files' text (never rendered at the app's
/// origin); anyone else gets a 404. Jo isn't in the project, so not in #checkout-app.</summary>
public class ArtifactAccessTests
{
    static async Task<(ResearcherThread T, Person Jo)> APageShownAndJoOutsideTheProject()
    {
        var (t, _) = await APageShownInRosasThread();
        return (t, await t.W.App.Join(t.W.Alex, "jo", "Jo"));
    }

    [Fact]
    public async Task GetArtifact_BySomeoneInTheChannel_ReturnsItsTitleKindVersionAndThread()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var a = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");

        Assert.Equal(("Tax APIs compared", "html", 1, t.Thread), (a.GetProperty("title").GetString(), a.GetProperty("kind").GetString(), a.GetProperty("version").GetInt32(), a.GetProperty("threadId").GetInt64()));
    }

    [Fact]
    public async Task GetArtifact_WithTwoVersions_ListsTheNewestFirst()
    {
        await using var t = await APageShownTwice();

        var a = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");

        Assert.Equal(new[] { 2, 1 }, a.GetProperty("versions").EnumerateArray().Select(v => v.GetProperty("version").GetInt32()));
    }

    [Fact]
    public async Task GetArtifact_BySomeoneNotInTheChannel_IsNotFound()
    {
        var (t, jo) = await APageShownAndJoOutsideTheProject();
        await using var _ = t;

        var r = await jo.Http.GetAsync("/api/artifacts/1");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RawFile_ForSomeoneNotInTheChannel_IsNotFound()
    {
        var (t, jo) = await APageShownAndJoOutsideTheProject();
        await using var _ = t;

        var r = await jo.Http.GetAsync("/api/artifacts/1/versions/1/raw/index.html");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Download_ForSomeoneNotInTheChannel_IsNotFound()
    {
        var (t, jo) = await APageShownAndJoOutsideTheProject();
        await using var _ = t;

        var r = await jo.Http.GetAsync("/api/artifacts/1/versions/1/download");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task GetArtifact_ThatDoesNotExist_IsNotFound()
    {
        var (t, jo) = await APageShownAndJoOutsideTheProject();
        await using var _ = t;

        var r = await jo.Http.GetAsync("/api/artifacts/999");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RawFile_IsServedAsATextAttachment()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var raw = await t.W.Rosa.Http.GetAsync("/api/artifacts/1/versions/1/raw/style.css");

        Assert.Equal(("text/plain", "attachment"), (raw.Content.Headers.ContentType!.MediaType, raw.Content.Headers.ContentDisposition!.DispositionType));
    }

    /// <summary>The app's copy of a page doesn't get the scheme script.</summary>
    [Fact]
    public async Task RawFile_OfAPage_IsThePageAsShown()
    {
        var (t, _) = await APageShownInRosasThread();
        await using var __ = t;

        var raw = await t.W.Rosa.Http.GetStringAsync("/api/artifacts/1/versions/1/raw/index.html");

        Assert.Equal(Page(), raw);
    }
}
