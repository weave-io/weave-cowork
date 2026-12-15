using YDotNet.Document;

namespace CoWork.Server;

/// <summary>
/// A Yjs document's state vector: for each client that wrote in it, how much it wrote (its next clock). Comparing the vector before and after an
/// edit says which clients' writing the edit carried, which is how a shared document knows who wrote what: every character is written by a client,
/// and the author who sent a client's writing first is that client's member ("Show who wrote what"). Read from Yjs's v1 encoding: a count, then
/// that many (client, clock) pairs, each a variable-length unsigned integer (lib0).
/// </summary>
public static class YjsStateVector
{
    public static Dictionary<ulong, ulong> Of(Doc doc)
    {
        using var tx = doc.ReadTransaction();
        return Decode(tx.StateVectorV1());
    }

    /// <summary>The clients of a whole state (a document's first edit, made on the server).</summary>
    public static IReadOnlyList<ulong> ClientsOf(byte[] state)
    {
        using var doc = new Doc();
        using (var tx = doc.WriteTransaction()) tx.ApplyV1(state);
        return Of(doc).Keys.Order().ToList();
    }

    /// <summary>The clients whose writing grew from <paramref name="before"/> to <paramref name="after"/>.</summary>
    public static IReadOnlyList<ulong> Advanced(Dictionary<ulong, ulong> before, Dictionary<ulong, ulong> after) =>
        after.Where(kv => !before.TryGetValue(kv.Key, out var was) || kv.Value > was).Select(kv => kv.Key).Order().ToList();

    public static Dictionary<ulong, ulong> Decode(byte[] v)
    {
        var at = 0;
        ulong Next()
        {
            ulong n = 0; var shift = 0;
            while (true)
            {
                if (at >= v.Length) throw new FormatException("A state vector ended early.");
                var b = v[at++];
                n |= (ulong)(b & 0x7f) << shift;
                if (b < 0x80) return n;
                shift += 7;
                if (shift > 63) throw new FormatException("A state vector's number is too long.");
            }
        }
        var result = new Dictionary<ulong, ulong>();
        if (v.Length == 0) return result;
        var count = Next();
        for (ulong i = 0; i < count; i++) { var client = Next(); result[client] = Next(); }
        return result;
    }
}
