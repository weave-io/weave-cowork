using System.Globalization;
using System.Text;

namespace CoWork.Server;

/// <summary>
/// The tokenizer of a BERT-style embedding model, in .NET (no Python): text to the ids the model was trained on, as Hugging Face's
/// BertNormalizer, BertPreTokenizer and WordPiece do it for an uncased vocabulary. Control characters go, every kind of white space is a space,
/// CJK ideographs stand alone, accents are stripped (NFD, then no non-spacing marks) and letters lowercased; words split on white space and every
/// punctuation mark; each word is the longest pieces the vocabulary has, later ones as "##piece", or [UNK] when it has none (or the word is over
/// 100 characters). The ids start with [CLS] and end with [SEP], at most <paramref name="maxTokens"/> in all.
/// </summary>
public sealed class WordPiece
{
    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly int _unk, _cls, _sep;
    private const int MaxWordChars = 100;

    public WordPiece(IEnumerable<string> vocabulary)
    {
        _vocab = new Dictionary<string, int>(StringComparer.Ordinal);
        var id = 0;
        foreach (var token in vocabulary) _vocab.TryAdd(token, id++);
        _lookup = _vocab.GetAlternateLookup<ReadOnlySpan<char>>();
        _unk = _vocab["[UNK]"]; _cls = _vocab["[CLS]"]; _sep = _vocab["[SEP]"];
    }

    /// <summary>A vocab.txt: one token per line, its id the line's number from 0.</summary>
    public static WordPiece FromFile(string path) => new(File.ReadAllLines(path, Encoding.UTF8));

    public List<int> Encode(string text, int maxTokens = 512)
    {
        var ids = new List<int> { _cls };
        foreach (var word in Words(Normalize(text)))
        {
            if (ids.Count >= maxTokens - 1) break;
            Pieces(word, ids);
        }
        if (ids.Count > maxTokens - 1) ids.RemoveRange(maxTokens - 1, ids.Count - (maxTokens - 1));
        ids.Add(_sep);
        return ids;
    }

    /// <summary>The normalizer: no control characters, white space as spaces, spaces around CJK ideographs, no accents, lowercase.</summary>
    internal static string Normalize(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var r in text.EnumerateRunes())
        {
            if (r.Value == 0 || r.Value == 0xFFFD || IsControl(r)) continue;
            if (IsWhiteSpace(r)) { sb.Append(' '); continue; }
            if (IsCjk(r.Value)) { sb.Append(' ').Append(r.ToString()).Append(' '); continue; }
            sb.Append(r.ToString());
        }
        var decomposed = sb.ToString().Normalize(NormalizationForm.FormD);
        var lower = new StringBuilder(decomposed.Length);
        foreach (var r in decomposed.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(r) == UnicodeCategory.NonSpacingMark) continue;
            lower.Append(Rune.ToLowerInvariant(r).ToString());
        }
        return lower.ToString();
    }

    /// <summary>The pre-tokenizer: words split on spaces, and every punctuation mark a word of its own.</summary>
    internal static IEnumerable<string> Words(string text)
    {
        var word = new StringBuilder();
        foreach (var r in text.EnumerateRunes())
        {
            if (r.Value == ' ') { if (word.Length > 0) { yield return word.ToString(); word.Clear(); } continue; }
            if (IsPunctuation(r))
            {
                if (word.Length > 0) { yield return word.ToString(); word.Clear(); }
                yield return r.ToString();
                continue;
            }
            word.Append(r.ToString());
        }
        if (word.Length > 0) yield return word.ToString();
    }

    /// <summary>One word as the longest pieces the vocabulary has, greedily from the left; [UNK] for the whole word when a part has none.</summary>
    private void Pieces(string word, List<int> ids)
    {
        if (word.EnumerateRunes().Count() > MaxWordChars) { ids.Add(_unk); return; }
        var found = new List<int>();
        var start = 0;
        var buffer = new char[2 + word.Length];
        while (start < word.Length)
        {
            var end = word.Length; var piece = -1;
            while (start < end)
            {
                ReadOnlySpan<char> candidate;
                if (start == 0) candidate = word.AsSpan(0, end);
                else
                {
                    buffer[0] = '#'; buffer[1] = '#';
                    word.AsSpan(start, end - start).CopyTo(buffer.AsSpan(2));
                    candidate = buffer.AsSpan(0, 2 + end - start);
                }
                if (_lookup.TryGetValue(candidate, out var id)) { piece = id; break; }
                end--;
                if (end > start && char.IsLowSurrogate(word[end]) && char.IsHighSurrogate(word[end - 1])) end--;   // never split a character in two
            }
            if (piece < 0) { ids.Add(_unk); return; }
            found.Add(piece);
            start = end;
        }
        ids.AddRange(found);
    }

    private static bool IsWhiteSpace(Rune r) => r.Value is '\t' or '\n' or '\r' or ' ' || Rune.IsWhiteSpace(r);

    private static bool IsControl(Rune r) =>
        r.Value is not ('\t' or '\n' or '\r')
        && Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned
            or UnicodeCategory.PrivateUse or UnicodeCategory.Surrogate;

    private static bool IsPunctuation(Rune r) =>
        (r.Value < 128 && char.IsAsciiLetterOrDigit((char)r.Value) is false && r.Value > 32 && r.Value != 127)
        || Rune.GetUnicodeCategory(r) is UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.ClosePunctuation
            or UnicodeCategory.FinalQuotePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.OtherPunctuation
            or UnicodeCategory.OpenPunctuation;

    private static bool IsCjk(int c) =>
        c is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0x20000 and <= 0x2A6DF or >= 0x2A700 and <= 0x2B73F
            or >= 0x2B740 and <= 0x2B81F or >= 0x2B820 and <= 0x2CEAF or >= 0xF900 and <= 0xFAFF or >= 0x2F800 and <= 0x2FA1F;
}
