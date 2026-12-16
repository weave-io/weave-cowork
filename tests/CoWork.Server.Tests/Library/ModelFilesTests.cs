using System.Net;
using System.Text;

namespace CoWork.Server.Tests.Library;

/// <summary>The embedding model's files (Library, slice 7): fetched once, kept only when they are the files CoWork pins by SHA-256.</summary>
public class ModelFilesTests
{
    sealed class Serves(string body) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)) });
        }
    }

    static EmbeddingModel AModelOf(string weights, string vocabulary) => new("tiny",
        new ModelFile("model.onnx", "onnx/model.onnx", Sha256(weights)), new ModelFile("vocab.txt", "vocab.txt", Sha256(vocabulary)), 0.5f, "https://models.test/tiny/");
    static string Sha256(string s) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    [Fact]
    public async Task Ensure_AFileThatIsntThePinnedOne_IsRefusedAndNotKept()
    {
        var models = Directory.CreateTempSubdirectory("cowork-models-").FullName;
        var model = AModelOf("the real weights", "the real vocabulary");

        await Assert.ThrowsAsync<InvalidDataException>(() => ModelFiles.EnsureAsync(models, model, new HttpClient(new Serves("something else")), null, default));

        Assert.Empty(Directory.GetFiles(ModelFiles.Folder(models, model)));
    }

    [Fact]
    public async Task Ensure_FilesThatArePinned_AreKeptInTheModelsFolder()
    {
        var models = Directory.CreateTempSubdirectory("cowork-models-").FullName;
        var model = AModelOf("same", "same");

        await ModelFiles.EnsureAsync(models, model, new HttpClient(new Serves("same")), null, default);

        Assert.True(ModelFiles.Present(models, model));
    }

    [Fact]
    public async Task Ensure_WithFilesAlreadyThere_FetchesNothing()
    {
        var models = Directory.CreateTempSubdirectory("cowork-models-").FullName;
        var model = AModelOf("same", "same");
        await ModelFiles.EnsureAsync(models, model, new HttpClient(new Serves("same")), null, default);
        var again = new Serves("same");

        await ModelFiles.EnsureAsync(models, model, new HttpClient(again), null, default);

        Assert.Empty(again.Asked);
    }

    [Fact]
    public async Task Ensure_FromAMirror_FetchesFromItInsteadOfTheModelsSource()
    {
        var models = Directory.CreateTempSubdirectory("cowork-models-").FullName;
        var served = new Serves("same");

        await ModelFiles.EnsureAsync(models, AModelOf("same", "same"), new HttpClient(served), "https://mirror.lumen.test/models/tiny", default);

        Assert.Equal(["https://mirror.lumen.test/models/tiny/onnx/model.onnx", "https://mirror.lumen.test/models/tiny/vocab.txt"], served.Asked);
    }

    [Fact]
    public void Dockerfile_FetchesEveryFileThatTheServerPins_AndChecksIt()
    {
        var dockerfile = File.ReadAllText(Path.Combine(Repo.Root, "deploy", "Dockerfile"));
        var model = EmbeddingModel.BgeSmall;

        Assert.All(model.Files, f => Assert.Contains($"-o {f.Name} {model.Source}{f.Path}", dockerfile));
        Assert.All(model.Files, f => Assert.Contains($"{f.Sha256} {f.Name}", dockerfile));
    }
}
