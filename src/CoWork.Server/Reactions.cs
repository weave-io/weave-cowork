using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Reactions on posts (Conversation; ideas/everyday-conversation, slice 1). A reaction is a fact in the post's own stream: ReactionAdded and
/// ReactionRemoved, by whoever reacted. An agent's 👀 is the same fact, added when a mention gives it the work.
/// </summary>
public static class Reactions
{
    /// <summary>What an agent adds to a post when a mention gives it the work: it took it, so nobody waits for an "on it".</summary>
    public const string TookIt = "👀";

    /// <summary>How many different emoji one post can carry.</summary>
    public const int MostPerPost = 20;

    /// <summary>The kinds of post people react to: what someone said, an outcome, an artifact or canvas card. Not tool rows, asks or notices.</summary>
    public static readonly string[] Reactable = ["text", "outcome", "artifact", "canvas"];

    /// <summary>One emoji on one post, and who added it, oldest first.</summary>
    public sealed record OnPost([property: JsonPropertyName("emoji")] string Emoji, [property: JsonPropertyName("memberIds")] IReadOnlyList<long> MemberIds);

    /// <summary>A single emoji (one grapheme, flags, skin tones and joined sequences included), not letters, digits or punctuation.</summary>
    public static bool IsEmoji(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 32 || new StringInfo(s).LengthInTextElements != 1) return false;
        // ASCII on its own is a letter, a digit or punctuation, unless it's a keycap (1️⃣) or a text glyph asked to show as emoji (❤ + U+FE0F)
        if (s.EnumerateRunes().First().Value < 0x80 && !s.Contains('\uFE0F') && !s.Contains('\u20E3')) return false;
        return s.EnumerateRunes().All(r => Rune.GetUnicodeCategory(r) is not (UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.SpaceSeparator
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Control));
    }

    /// <summary>The reactions on these posts, each emoji once in the order it was first added.</summary>
    public static Dictionary<long, IReadOnlyList<OnPost>> Of(SqliteConnection c, IEnumerable<long> postIds)
    {
        var ids = postIds.ToArray();
        if (ids.Length == 0) return new();
        var rows = c.Query<(long PostId, string Emoji, long MemberId)>(
            "SELECT post_id, emoji, member_id FROM reactions WHERE post_id IN @ids ORDER BY created_at, rowid", new { ids });
        return rows.GroupBy(r => r.PostId).ToDictionary(g => g.Key,
            g => (IReadOnlyList<OnPost>)g.GroupBy(r => r.Emoji).Select(e => new OnPost(e.Key, e.Select(r => r.MemberId).ToList())).ToList());
    }

    /// <summary>The event that records a member's reaction, in the post's stream.</summary>
    public static NewEvent Added(PostRow post, long memberId, string emoji, long? onBehalfOf = null, int? causedBy = null) =>
        new(Q.StreamOf(post), "ReactionAdded", new { postId = post.Id, channelId = post.ChannelId, threadId = post.ThreadId, emoji }, memberId, onBehalfOf, CausedByIndex: causedBy);
}
