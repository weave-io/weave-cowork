using System.Globalization;
using System.Text.RegularExpressions;

namespace CoWork.Server;

/// <summary>
/// Memory (Agents; ideas/memory, slices 1 to 4): what agents carry from one thread to the next. A memory belongs to one layer: Lumen Labs' (the
/// server's: every agent everywhere starts with it, and only admins keep what goes in; agents and people suggest), a project's
/// (every agent in the project starts with it), a channel's own (what was learned in a private channel, or a channel not everyone in its project
/// may see, or a group message: only that channel's people see it, and only its threads start with it), an agent's own (told by whoever answers
/// for it) or a person's own (theirs alone: what they told an agent, and what agents learned in their direct messages). It was <b>told</b> by a person or <b>learned</b> by an agent. These are its rules,
/// the same wherever a memory is saved.
/// </summary>
public static class MemoryRules
{
    public const string Server = "server", Project = "project", Channel = "channel", Agent = "agent", Person = "person";
    public const string Told = "told", Learned = "learned";

    /// <summary>The longest memory, in characters: a fact in a sentence or two, never a document.</summary>
    public const int MaxLength = 400;
    /// <summary>The longest "how it knows", in characters.</summary>
    public const int MaxHowLength = 160;
    public const int ServerCap = 20, ProjectCap = 40, ChannelCap = 15, AgentCap = 15, PersonCap = 30;
    /// <summary>A person's switch "What agents learn about you": keep what they learn, with Undo; ask me first (the default); never.</summary>
    public const string Keep = "keep", Ask = "ask", Never = "never";
    /// <summary>How many days of use a learned memory lasts: days a task started in its layer, not calendar days, so a quiet week doesn't empty
    /// it. Learned again, it lasts twice as long, up to <see cref="MaxLifetime"/>. Told memories last until someone forgets them.</summary>
    public const int LearnedLifetime = 7, MaxLifetime = 56;
    /// <summary>What a harness session starts with, at most, in tokens (about four characters each).</summary>
    public const int Budget = 2000;

    /// <summary>A layer's stream: memory-project-3, memory-person-7; the server's has one, memory-server.</summary>
    public static string Stream(string layer, long ownerId) => layer == Server ? "memory-server" : $"memory-{layer}-{ownerId}";
    public static int Cap(string layer) => layer switch { Server => ServerCap, Agent => AgentCap, Person => PersonCap, Channel => ChannelCap, _ => ProjectCap };

    /// <summary>Whether a layer's texts are kept out of the event store (in memory_texts), so forgetting one deletes it and can't be undone: a
    /// person's, and a channel's (a private channel's or a group message's, whose people can change: someone who left mustn't read it back).</summary>
    public static bool KeptApart(string layer) => layer is Person or Channel;
    public static string NewId() => "mem-" + Guid.NewGuid().ToString("N")[..10];

    /// <summary>Roughly how many tokens a text costs a model: a quarter of its characters, rounded up.</summary>
    public static int Tokens(string text) => (text.Length + 3) / 4;

    /// <summary>The day a time falls on, in UTC: what days of use are counted in.</summary>
    public static string Day(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>How many days of use a learned memory has left: its lifetime less the days a task started in its layer after the day it was
    /// saved (or edited, or learned again). Null for a told memory, which doesn't expire. Below zero: expired.</summary>
    public static int? DaysLeft(int? lifetime, long since, IEnumerable<string> daysOfUse)
    {
        if (lifetime is not { } days) return null;
        var from = Day(since);
        return days - daysOfUse.Count(d => string.CompareOrdinal(d, from) > 0);
    }

    public static bool IsExpired(int? daysLeft) => daysLeft is < 0;

    /// <summary>How long a lesson learned again lasts: twice what it had, up to <see cref="MaxLifetime"/>.</summary>
    public static int Relearned(int? lifetime) => Math.Min((lifetime ?? LearnedLifetime) * 2, MaxLifetime);

    /// <summary>What's wrong with a memory's text, or null: empty, too long, or it looks like a secret.</summary>
    public static string? Problem(string text)
    {
        if (text.Length == 0) return "Say what to remember.";
        if (text.Length > MaxLength) return $"A memory is {MaxLength} characters at most (this one is {text.Length}): one fact in a sentence or two. Nothing was saved.";
        if (LooksLikeASecret(text)) return "That looks like a secret (a key, a token or a password), and secrets are never kept in memory. Nothing was saved.";
        return null;
    }

    /// <summary>A "how it knows" as it's kept: one line, trimmed, cut to <see cref="MaxHowLength"/>; null when there's nothing.</summary>
    public static string? CleanHow(string? how)
    {
        if (string.IsNullOrWhiteSpace(how)) return null;
        var line = string.Join(' ', how.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        return line.Length <= MaxHowLength ? line : line[..(MaxHowLength - 1)].TrimEnd() + "…";
    }

    static readonly Regex[] Secrets =
    [
        new(@"-----BEGIN [A-Z ]*PRIVATE KEY-----"),
        new(@"\b(sk|pk|rk)-[A-Za-z0-9_\-]{16,}"),                                  // model providers', payment providers' keys
        new(@"\b(ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}|\bgithub_pat_[A-Za-z0-9_]{20,}"),
        new(@"\bxox[abprs]-[A-Za-z0-9-]{10,}"),
        new(@"\bAKIA[0-9A-Z]{16}\b"),
        new(@"\bAIza[0-9A-Za-z_\-]{30,}"),
        new(@"\beyJ[A-Za-z0-9_\-]{8,}\.eyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}"),  // a JSON web token
        new(@"(?i)\b(password|passwd|pwd|secret|api[_\- ]?key|access[_\- ]?key|token|bearer)\b\s*(is\s*|[:=]\s*)[""']?[^\s""']{6,}"),
        new(@"(?i)://[^/\s:@]+:[^/\s@]+@"),                                          // credentials in an address
        new(@"\b(?=[A-Za-z0-9+/_\-]*[0-9])(?=[A-Za-z0-9+/_\-]*[a-z])(?=[A-Za-z0-9+/_\-]*[A-Z])[A-Za-z0-9+/_\-]{40,}\b"),   // a long random string
    ];

    /// <summary>Whether a text looks like it holds a key, a token or a password. A false alarm only means the agent words it again.</summary>
    public static bool LooksLikeASecret(string text) => Secrets.Any(r => r.IsMatch(text));
}

/// <summary>
/// Whether two memories say much the same: how CoWork recognises a lesson an agent learned again after it expired (Weave Fleet's way). Agents
/// word the same lesson differently each time, so this compares the words that carry it (commands, tools, paths), not the sentence. A miss
/// only means the lesson starts over with a week; a false match only gives a memory a longer life.
/// </summary>
public static class MemoryText
{
    /// <summary>The similarity from which two memories count as the same lesson.</summary>
    public const double SameLesson = 0.6;
    const int FewestShared = 3;

    static readonly HashSet<string> Filler = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "but", "so", "to", "of", "in", "on", "at", "for", "from", "with", "by", "as",
        "is", "are", "was", "were", "be", "been", "it", "its", "it's", "this", "that", "these", "those", "there", "here",
        "do", "does", "don't", "doesn't", "not", "no", "can", "can't", "cannot", "will", "won't", "would", "should",
        "use", "using", "used", "instead", "rather", "than", "then", "when", "if", "into", "out", "up", "via", "per",
        "has", "have", "had", "which", "what", "who", "all", "any", "every", "also", "only", "just", "always", "never",
        "first", "after", "before", "because", "since", "about", "over", "under", "more", "less", "same", "other",
    };

    /// <summary>The words two memories share over the words in the shorter one, from 0 to 1; zero when they share fewer than three.</summary>
    public static double Similarity(string first, string second)
    {
        var a = Words(first); var b = Words(second);
        if (a.Count == 0 || b.Count == 0) return 0;
        var shared = a.Count(b.Contains);
        return shared < FewestShared ? 0 : (double)shared / Math.Min(a.Count, b.Count);
    }

    internal static HashSet<string> Words(string text)
    {
        var words = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var word = raw.Trim('`', '"', '\'', '“', '”', '‘', '’', '(', ')', '[', ']', ',', '.', ';', ':', '!', '?');
            if (word.Length < 2 || Filler.Contains(word)) continue;
            words.Add(Stem(word));
        }
        return words;
    }

    /// <summary>A plural or tense ending off, so "times out" and "timed out", "repos" and "repo" meet.</summary>
    internal static string Stem(string word)
    {
        if (word.Length > 4 && word.EndsWith("ing", StringComparison.Ordinal)) word = word[..^3];
        else if (word.Length > 3 && word.EndsWith("ed", StringComparison.Ordinal)) word = word[..^2];
        else if (word.Length > 3 && word.EndsWith('s') && !word.EndsWith("ss", StringComparison.Ordinal)) word = word[..^1];
        return word.Length > 3 && word.EndsWith('e') ? word[..^1] : word;
    }
}
