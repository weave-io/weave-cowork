using System.Runtime.InteropServices;
using Microsoft.ML.OnnxRuntime;

namespace CoWork.Server;

/// <summary>
/// What turns text into a vector for the catalogue (Library, slice 7): the embedding model the server runs itself, on the CPU. Nothing else in
/// the server knows which model it is; tests give a fake.
/// </summary>
public interface IEmbedder
{
    /// <summary>Which model made a vector, stored beside it, so vectors from another model are made again rather than compared.</summary>
    string Model { get; }
    /// <summary>The least cosine similarity between a query and a text that counts as a match: below it, the text isn't about the query.</summary>
    float Related { get; }
    /// <summary>The text's vector, of length 1 (so a dot product is the cosine).</summary>
    float[] Embed(string text);
}

/// <summary>
/// A BERT-style embedding model in ONNX Runtime on the CPU, one thread: the text through <see cref="WordPiece"/>, the model's first token
/// ([CLS]) of its last hidden state as the vector, scaled to length 1. Thread safe: ONNX Runtime's Run may be called at the same time.
/// </summary>
public sealed class OnnxEmbedder : IEmbedder, IDisposable
{
    private readonly InferenceSession _session;
    private readonly WordPiece _tokens;
    private readonly string _output;

    public string Model { get; }
    public float Related { get; }

    public OnnxEmbedder(EmbeddingModel model, string folder)
    {
        Model = model.Name; Related = model.Related;
        _tokens = WordPiece.FromFile(Path.Combine(folder, model.Vocabulary.Name));
        // one thread: an embedding is a few milliseconds, and the server has other work; no arena, so a long text's buffers aren't kept
        var options = new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1, EnableCpuMemArena = false, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        _session = new InferenceSession(Path.Combine(folder, model.Weights.Name), options);
        _output = _session.OutputMetadata.Keys.First();
    }

    public float[] Embed(string text)
    {
        var ids = _tokens.Encode(text);
        var n = ids.Count;
        var input = new long[n]; var mask = new long[n]; var types = new long[n];
        for (var i = 0; i < n; i++) { input[i] = ids[i]; mask[i] = 1; }
        long[] shape = [1, n];
        using var a = OrtValue.CreateTensorValueFromMemory(input, shape);
        using var b = OrtValue.CreateTensorValueFromMemory(mask, shape);
        using var c = OrtValue.CreateTensorValueFromMemory(types, shape);
        var inputs = new Dictionary<string, OrtValue> { ["input_ids"] = a, ["attention_mask"] = b };
        if (_session.InputMetadata.ContainsKey("token_type_ids")) inputs["token_type_ids"] = c;
        using var run = new RunOptions();
        using var outputs = _session.Run(run, inputs, [_output]);
        var hidden = outputs[0].GetTensorDataAsSpan<float>();
        var dims = (int)outputs[0].GetTensorTypeAndShape().Shape[^1];
        return VectorMath.Unit(hidden[..dims].ToArray());
    }

    public void Dispose() => _session.Dispose();
}

/// <summary>Vectors as the catalogue keeps and compares them: length 1, stored as little-endian 32-bit floats.</summary>
public static class VectorMath
{
    public static float[] Unit(float[] v)
    {
        var norm = MathF.Sqrt(Dot(v, v));
        if (norm > 0) for (var i = 0; i < v.Length; i++) v[i] /= norm;
        return v;
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) return 0;
        var sum = System.Numerics.Vector<float>.Zero;
        var width = System.Numerics.Vector<float>.Count;
        var i = 0;
        for (; i <= a.Length - width; i += width)
            sum += new System.Numerics.Vector<float>(a[i..]) * new System.Numerics.Vector<float>(b[i..]);
        var total = System.Numerics.Vector.Sum(sum);
        for (; i < a.Length; i++) total += a[i] * b[i];
        return total;
    }

    public static byte[] ToBlob(float[] v) => MemoryMarshal.AsBytes(v.AsSpan()).ToArray();
    public static ReadOnlySpan<float> FromBlob(byte[] blob) => MemoryMarshal.Cast<byte, float>(blob);

    /// <summary>
    /// Reciprocal rank fusion: each list adds 1 / (60 + its rank) to an item's score, so an item near the top of either list, or fairly high in
    /// both, comes first. Ties keep the order of the first list, then the second.
    /// </summary>
    public static List<T> Fuse<T>(IReadOnlyList<T> words, IReadOnlyList<T> vectors) where T : notnull
    {
        const double k = 60;
        var score = new Dictionary<T, double>(); var order = new List<T>();
        foreach (var list in new[] { words, vectors })
            for (var rank = 0; rank < list.Count; rank++)
            {
                if (!score.ContainsKey(list[rank])) { score[list[rank]] = 0; order.Add(list[rank]); }
                score[list[rank]] += 1 / (k + rank + 1);
            }
        return order.Select((item, i) => (item, i)).OrderByDescending(x => score[x.item]).ThenBy(x => x.i).Select(x => x.item).ToList();
    }
}
