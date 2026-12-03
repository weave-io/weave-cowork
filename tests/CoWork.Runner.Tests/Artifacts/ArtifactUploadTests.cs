using System.Net;
using System.Text.Json;

namespace CoWork.Runner.Tests.Artifacts;

/// <summary>What the runner sends the server for cowork_show: a manifest and the files, with the runner's token and the thread; or, when
/// nothing could be picked, why, which the agent hears as the tool's answer.</summary>
public class ArtifactUploadTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "cowork-artifact-test-" + Guid.NewGuid().ToString("N"));
    readonly string _ws;
    public ArtifactUploadTests() { _ws = Path.Combine(_root, "ws"); Directory.CreateDirectory(_ws); }
    public void Dispose() { try { Directory.Delete(_root, true); } catch { } }

    /// <summary>The server's artifact route: remembers the address, the headers and each multipart part of the last upload.</summary>
    sealed class Recorder : HttpMessageHandler
    {
        public string? Url, Auth, Thread; public Dictionary<string, string> Parts = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Url = r.RequestUri!.ToString(); Auth = r.Headers.Authorization!.ToString(); Thread = r.Headers.GetValues("X-Cowork-Thread").Single();
            Parts.Clear();
            foreach (var part in (MultipartFormDataContent)r.Content!)
                Parts[part.Headers.ContentDisposition!.Name!.Trim('"')] = await part.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    /// <summary>Uploads reports/r/index.html and its a.css for request req-9 of thread 42.</summary>
    async Task<Recorder> APageUploaded()
    {
        Directory.CreateDirectory(Path.Combine(_ws, "reports", "r"));
        File.WriteAllText(Path.Combine(_ws, "reports", "r", "index.html"), "<p>hi</p>"); File.WriteAllText(Path.Combine(_ws, "reports", "r", "a.css"), "p{}");
        var (picked, _) = ArtifactFiles.Pick(_ws, "reports/r/index.html");
        var seen = new Recorder();
        await ArtifactFiles.Upload(new HttpClient(seen), "http://cowork.test/", "tok-1", 42, "req-9", picked, null);
        return seen;
    }

    static JsonElement TheManifest(Recorder seen) => JsonDocument.Parse(seen.Parts["manifest"]).RootElement;

    [Fact]
    public async Task Upload_APage_PostsToTheRequestsArtifactRoute()
    {
        var seen = await APageUploaded();

        Assert.Equal("http://cowork.test/api/runner/artifacts/req-9", seen.Url);
    }

    [Fact]
    public async Task Upload_APage_CarriesTheRunnersTokenAndTheThread()
    {
        var seen = await APageUploaded();

        Assert.Equal(("Bearer tok-1", "42"), (seen.Auth, seen.Thread));
    }

    [Fact]
    public async Task Upload_APage_SendsAManifestWithItsPathAndEntry()
    {
        var manifest = TheManifest(await APageUploaded());

        Assert.Equal(("reports/r/index.html", "index.html"), (manifest.GetProperty("path").GetString(), manifest.GetProperty("entry").GetString()));
    }

    [Fact]
    public async Task Upload_APage_ListsItsFilesInTheManifest()
    {
        var manifest = TheManifest(await APageUploaded());

        Assert.Equal(new[] { "a.css", "index.html" }, manifest.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("path").GetString()));
    }

    [Fact]
    public async Task Upload_APage_SendsEachFileAsAPartInTheManifestsOrder()
    {
        var seen = await APageUploaded();

        Assert.Equal(("p{}", "<p>hi</p>"), (seen.Parts["file0"], seen.Parts["file1"]));
    }

    [Fact]
    public async Task Upload_WhenNothingCouldBePicked_SendsWhyInTheManifest()
    {
        // why nothing could be sent goes the same way
        var seen = new Recorder();

        await ArtifactFiles.Upload(new HttpClient(seen), "http://cowork.test", "tok-1", 42, "req-10", null, "There's no file at x.");

        Assert.Equal("There's no file at x.", TheManifest(seen).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Upload_AFileOutsideTheWorkspace_SendsTheAnswerThatSaysWhereToWriteIt()
    {
        // the agent hears it as the tool's answer: the runner sends it in place of the files
        var answer = ArtifactFiles.Pick(_ws, "/tmp/opencode/tax-report.html").Error;
        var seen = new Recorder();

        await ArtifactFiles.Upload(new HttpClient(seen), "http://cowork.test", "tok-1", 42, "req-11", null, answer);

        Assert.Equal(answer, TheManifest(seen).GetProperty("error").GetString());
    }
}
