using System.Security.Cryptography;

namespace CoWork.Server;

/// <summary>One file of a model: its name in the model's folder, where it's fetched from under the source, and its SHA-256.</summary>
public sealed record ModelFile(string Name, string Path, string Sha256);

/// <summary>
/// The embedding model the server runs (Library, slice 7), pinned by its files' SHA-256: a file that doesn't match is never loaded.
/// <see cref="Source"/> is where it's fetched from once, at start, when it isn't in the models folder yet (a revision that never changes).
/// </summary>
public sealed record EmbeddingModel(string Name, ModelFile Weights, ModelFile Vocabulary, float Related, string Source)
{
    /// <summary>
    /// bge-small-en-v1.5 (BAAI, MIT licence, not gated): 384 dimensions, English, a BERT tokenizer that runs in .NET; int8 ONNX weights (34 MB),
    /// converted from BAAI's model for Transformers.js. A card scores 0.65 to 0.8 against a query about it and under 0.55 against one about
    /// something else (measured on invented cards, 16 December 2026), so 0.56 is where a match starts.
    /// </summary>
    public static readonly EmbeddingModel BgeSmall = new("bge-small-en-v1.5",
        new ModelFile("model_quantized.onnx", "onnx/model_quantized.onnx", "6c9c6101a956d62dfb5e7190c538226c0c5bb9cb27b651234b6df063ee7dbfe4"),
        new ModelFile("vocab.txt", "vocab.txt", "07eced375cec144d27c900241f3e339478dec958f92fddbc551f295c992038a3"),
        Related: 0.56f,
        Source: "https://huggingface.co/Xenova/bge-small-en-v1.5/resolve/ea104dacec62c0de699686887e3f920caeb4f3e3/");

    public IEnumerable<ModelFile> Files => [Weights, Vocabulary];
}

/// <summary>
/// The model's files in the models folder (<c>{models}/{model}/</c>): checked against their SHA-256, fetched once when missing, never at query
/// time. A download goes to a file of its own and is moved into place only once it matches, so two servers sharing the folder never read half a file.
/// </summary>
public static class ModelFiles
{
    public static string Folder(string models, EmbeddingModel model) => Path.Combine(models, model.Name);

    /// <summary>Whether every file is there and matches its SHA-256.</summary>
    public static bool Present(string models, EmbeddingModel model) =>
        model.Files.All(f => File.Exists(Path.Combine(Folder(models, model), f.Name)) && Sha256Of(Path.Combine(Folder(models, model), f.Name)) == f.Sha256);

    /// <summary>Fetches the files that are missing or don't match from <paramref name="source"/> (the model's own unless given), checking each.</summary>
    public static async Task EnsureAsync(string models, EmbeddingModel model, HttpClient http, string? source, CancellationToken ct)
    {
        var folder = Folder(models, model);
        Directory.CreateDirectory(folder);
        foreach (var f in model.Files)
        {
            var path = Path.Combine(folder, f.Name);
            if (File.Exists(path) && Sha256Of(path) == f.Sha256) continue;
            var url = (source ?? model.Source).TrimEnd('/') + "/" + f.Path;
            var part = path + $".{Environment.ProcessId}-{Guid.NewGuid():N}.part";
            try
            {
                using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    r.EnsureSuccessStatusCode();
                    await using var body = await r.Content.ReadAsStreamAsync(ct);
                    await using var file = File.Create(part);
                    await body.CopyToAsync(file, ct);
                }
                var got = Sha256Of(part);
                if (got != f.Sha256) throw new InvalidDataException($"{url} isn't the file CoWork expects: its SHA-256 is {got}, not {f.Sha256}");
                File.Move(part, path, overwrite: true);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }
    }

    public static string Sha256Of(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(s));
    }
}
