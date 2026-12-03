using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Redacting a version removes its bytes and keeps the fact that it was shown; deleting the channel removes the artifact and every
/// file. The agent's owner or an admin redacts: Alex is both, Rosa neither.</summary>
public class ArtifactRedactionTests
{
    static string Sha(TestApp app, string path, int version) =>
        app.Sql().ExecuteScalar<string>("SELECT sha256 FROM artifact_files WHERE artifact_id=1 AND version=@version AND path=@path", new { version, path })!;

    static bool Stored(TestApp app, string sha) => File.Exists(Path.Combine(app.ArtifactsDir, sha[..2], sha));

    static Task<HttpResponseMessage> Redact(Person who, int version) => who.Http.PostAsJsonAsync("/api/artifacts/1/redact", new { version });

    static Task<JsonElement> Artifact(ResearcherThread t) => t.W.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/artifacts/1");

    [Fact]
    public async Task GetArtifact_ForSomeoneWhoNeitherOwnsTheAgentNorIsAnAdmin_SaysTheyCanNotRedact()
    {
        await using var t = await APageShownTwice();

        var a = await Artifact(t);

        Assert.False(a.GetProperty("canRedact").GetBoolean());
    }

    [Fact]
    public async Task Redact_BySomeoneWhoNeitherOwnsTheAgentNorIsAnAdmin_IsForbidden()
    {
        await using var t = await APageShownTwice();

        var r = await Redact(t.W.Rosa, 1);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Redact_MakesTheVersionsAddressNotFound()
    {
        await using var t = await APageShownTwice();
        var v1 = await AddressOf(t, 1);

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await t.W.App.CreateClient().GetAsync(v1)).StatusCode);
    }

    [Fact]
    public async Task Redact_DeletesTheVersionsFiles()
    {
        await using var t = await APageShownTwice();
        var v1Page = Sha(t.W.App, "index.html", 1);

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.False(Stored(t.W.App, v1Page));
    }

    [Fact]
    public async Task Redact_KeepsAFileAnotherVersionStillNames()
    {
        await using var t = await APageShownTwice();
        var shared = Sha(t.W.App, "style.css", 1);

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.True(Stored(t.W.App, shared));
    }

    [Fact]
    public async Task Redact_MarksTheVersionRedacted()
    {
        await using var t = await APageShownTwice();

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.Equal(1, t.W.App.Sql().ExecuteScalar<int>("SELECT redacted FROM artifact_versions WHERE artifact_id=1 AND version=1"));
    }

    [Fact]
    public async Task Redact_KeepsTheFactThatItWasShown()
    {
        await using var t = await APageShownTwice();

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.Equal(2, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='ArtifactPublished'"));
    }

    [Fact]
    public async Task Redact_ShowsTheRedactedVersionOnEveryCard()
    {
        await using var t = await APageShownTwice();

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        Assert.All(t.W.App.Sql().Query<string>("SELECT meta FROM posts WHERE kind='artifact'"),
            m => Assert.Equal("[1]", JsonDocument.Parse(m).RootElement.GetProperty("latest").GetProperty("redacted").GetRawText()));
    }

    [Fact]
    public async Task GetArtifact_AfterAVersionIsRedacted_ShowsItRedactedWithNoAddress()
    {
        await using var t = await APageShownTwice();

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        var v1 = (await Artifact(t)).GetProperty("versions")[1];
        Assert.True(v1.GetProperty("redacted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, v1.GetProperty("url").ValueKind);
    }

    [Fact]
    public async Task Redact_IsInTheAudit()
    {
        await using var t = await APageShownTwice();

        (await Redact(t.W.Alex, 1)).EnsureSuccessStatusCode();

        await t.W.App.Services.GetRequiredService<ProjectionRunner>().CatchUpAsync();
        Assert.Contains("Alex redacted v1 of “Tax APIs compared” in #checkout-app. Its files are gone; that it was shown stays.", t.W.App.Sql().Query<string>("SELECT sentence FROM audit_entries"));
    }

    [Fact]
    public async Task DeleteChannel_RemovesItsArtifacts()
    {
        await using var t = await APageShownTwice();

        (await t.W.Alex.Http.DeleteAsync($"/api/channels/{t.W.Channel}")).EnsureSuccessStatusCode();

        using var c = t.W.App.Sql();
        Assert.Equal((0, 0), (c.ExecuteScalar<int>("SELECT COUNT(*) FROM artifacts"), c.ExecuteScalar<int>("SELECT COUNT(*) FROM artifact_files")));
    }

    [Fact]
    public async Task DeleteChannel_RemovesItsArtifactsStoredFiles()
    {
        await using var t = await APageShownTwice();

        (await t.W.Alex.Http.DeleteAsync($"/api/channels/{t.W.Channel}")).EnsureSuccessStatusCode();

        Assert.Empty(Directory.EnumerateFiles(t.W.App.ArtifactsDir, "*", SearchOption.AllDirectories).Where(f => !Path.GetFileName(f).StartsWith('.')));
    }

    [Fact]
    public async Task GetArtifact_AfterItsChannelIsDeleted_IsNotFound()
    {
        await using var t = await APageShownTwice();

        (await t.W.Alex.Http.DeleteAsync($"/api/channels/{t.W.Channel}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await t.W.Rosa.Http.GetAsync("/api/artifacts/1")).StatusCode);
    }
}
