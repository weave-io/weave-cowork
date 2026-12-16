using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>Where one member is in a thread's canvases: the tab (<c>kind:id</c>, as the canvas host names it), where in it (what the kind
/// reports: a scroll position, a caret; opaque here), and whom they follow.</summary>
public sealed record PresenceEntry(long MemberId, string Tab, JsonElement? Position, long? Following, long At);

/// <summary>
/// Presence (docs/architecture/model/contexts/artifacts.c4): who has which of a thread's canvases open and where they are in it. It lives in
/// memory only and is never recorded: nobody can look back at where someone was. Each browser connection is in at most one thread's canvases
/// at a time; a member with two browsers shows where they last moved. It goes when they close the canvas or disconnect. The app hub sends
/// it only to those who see the thread (its channel's group), and following someone and "bring everyone here" read it.
/// </summary>
public sealed class CanvasPresence(TimeProvider clock)
{
    /// <summary>The most a position may weigh, as JSON: a caret and a selection, not a document.</summary>
    public const int MaxPosition = 4 * 1024;

    static readonly Regex TabName = new("^[a-z0-9][a-z0-9._-]{0,63}:[0-9]{1,18}$", RegexOptions.CultureInvariant);

    readonly object _l = new();
    readonly Dictionary<string, (long Thread, long Channel, PresenceEntry Entry)> _bySource = new();
    /// <summary>How many times presence has changed since the server started: what numbers each presence the hub sends.</summary>
    long _changes;

    /// <summary>Whether a tab's name is one the canvas host makes (<c>plan:4</c>, <c>artifact:12</c>).</summary>
    public static bool IsTab(string? tab) => tab is not null && TabName.IsMatch(tab);

    /// <summary>Puts a source (a browser's connection) in a thread's canvas at a position, leaving any other thread. Returns the threads (with
    /// their channels) whose presence changed.</summary>
    public List<(long Thread, long Channel)> Where(string source, long member, long thread, long channel, string tab, JsonElement? position, long? following)
    {
        lock (_l)
        {
            var changed = new List<(long, long)>();
            if (_bySource.TryGetValue(source, out var old) && old.Thread != thread) changed.Add((old.Thread, old.Channel));
            _bySource[source] = (thread, channel, new PresenceEntry(member, tab, position?.Clone(), following, clock.GetUtcNow().ToUnixTimeMilliseconds()));
            _changes++;
            changed.Add((thread, channel));
            return changed;
        }
    }

    /// <summary>Takes a source out of whatever thread's canvases it was in. Returns that thread, if any.</summary>
    public List<(long Thread, long Channel)> Leave(string source)
    {
        lock (_l)
        {
            if (!_bySource.Remove(source, out var old)) return [];
            _changes++;
            return [(old.Thread, old.Channel)];
        }
    }

    /// <summary>Takes a source out if it's still where it was (<paramref name="position"/>, as JSON): an agent that wrote leaves after a while,
    /// unless it wrote again since. Returns its thread, if it left.</summary>
    public List<(long Thread, long Channel)> LeaveIfStill(string source, string position)
    {
        lock (_l)
        {
            if (!_bySource.TryGetValue(source, out var now) || now.Entry.Position?.GetRawText() != position) return [];
            _bySource.Remove(source);
            _changes++;
            return [(now.Thread, now.Channel)];
        }
    }

    /// <summary>Who is in a thread's canvases: one entry per member, where they last moved.</summary>
    public List<PresenceEntry> In(long thread)
    {
        lock (_l)
            return _bySource.Values.Where(v => v.Thread == thread).Select(v => v.Entry)
                .GroupBy(e => e.MemberId).Select(g => g.MaxBy(e => e.At)!).OrderBy(e => e.MemberId).ToList();
    }

    /// <summary>The sources in a thread's canvases, other than <paramref name="member"/>'s: whom "bring everyone here" reaches.</summary>
    public List<string> SourcesIn(long thread, long exceptMember)
    {
        lock (_l) return _bySource.Where(kv => kv.Value.Thread == thread && kv.Value.Entry.MemberId != exceptMember).Select(kv => kv.Key).ToList();
    }

    /// <summary>A thread and the channel it's in, if <paramref name="member"/> may see it; and whether <paramref name="tab"/> is one of its
    /// canvases (an artifact in it, or a canvas of that kind in it).</summary>
    public static (long Channel, bool TabInThread)? Place(SqliteConnection c, long thread, long member, string? tab)
    {
        var channel = c.QueryFirstOrDefault<long?>("SELECT channel_id FROM threads WHERE root_id=@thread", new { thread });
        if (channel is null || !Access.CanSee(c, channel.Value, member)) return null;
        if (tab is null) return (channel.Value, true);
        var colon = tab.LastIndexOf(':');
        var (kind, id) = (tab[..colon], long.Parse(tab[(colon + 1)..]));
        var inThread = kind == "artifact"
            ? c.QueryFirstOrDefault<long?>("SELECT thread_id FROM artifacts WHERE id=@id", new { id }) == thread
            : c.QueryFirstOrDefault<long?>("SELECT thread_id FROM canvases WHERE id=@id AND kind=@kind", new { id, kind }) == thread;
        return (channel.Value, inThread);
    }

    /// <summary>What the hub sends: <c>canvas-presence</c>, the whole thread's presence each time (it's small), numbered (<c>sequence</c>) by
    /// how many times presence had changed when it was taken. Two changes at once can reach a browser in either order, so a browser keeps the
    /// highest number it has heard for a thread since it connected and drops an older one that arrives after it.</summary>
    public object Payload(long thread)
    {
        lock (_l)
            return new
            {
                threadId = thread,
                sequence = _changes,
                members = In(thread).Select(e => new { memberId = e.MemberId, tab = e.Tab, position = e.Position, following = e.Following, at = e.At }).ToList(),
            };
    }
}
