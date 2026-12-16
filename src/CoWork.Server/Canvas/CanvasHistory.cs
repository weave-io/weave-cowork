using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

/// <summary>
/// Canvas history (versions of a canvas, mockups/cowork/canvas-versions.html): the versions a canvas's picker lists, read from its own stream,
/// canvas-{id}. A canvas changes with every edit, which for a document is every couple of seconds while anyone types, and for a frame kind every
/// drag; listing each change as a version would make thousands. So the changes (CanvasOpened, CanvasStateChanged, DocumentEdited) are grouped:
/// a version runs until nobody has changed the canvas for <see cref="QuietGap"/>, or for at most <see cref="Longest"/> of steady work, and is
/// named by its time and who changed it. It is a view and nothing else: no command makes one and no event records one, so picking a version shows
/// the canvas at its last change (<c>to_version</c>), the same stream version a link or a quote names.
/// </summary>
public sealed class CanvasHistory : IInlineProjection
{
    /// <summary>A version ends once nobody has changed the canvas for this long.</summary>
    public static readonly TimeSpan QuietGap = TimeSpan.FromMinutes(5);
    /// <summary>A version that keeps being changed ends after this long, so a day of steady work isn't one version.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);

    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "CanvasOpened": case "CanvasStateChanged": case "DocumentEdited":
                Changed(x, e.Long("canvasId"), e.Version, e.OccurredAt, e.ActorId is > 0 ? e.ActorId : null, e.Str("service"));
                break;
            case "ChannelDeleted":
                x.Execute("DELETE FROM canvas_history WHERE canvas_id IN (SELECT id FROM canvases WHERE channel_id=@ch)", new { ch = e.Long("channelId") });
                break;
        }
    }

    sealed class Row
    {
        public long FromVersion { get; set; } public long StartedAt { get; set; } public long EndedAt { get; set; }
        public string Authors { get; set; } = "[]"; public string Services { get; set; } = "[]";
    }

    static void Changed(ProjectionContext x, long canvasId, int version, long at, long? author, string? service)
    {
        var last = x.Query<Row>("SELECT from_version AS FromVersion, started_at AS StartedAt, ended_at AS EndedAt, authors, services FROM canvas_history WHERE canvas_id=@canvasId ORDER BY from_version DESC LIMIT 1",
            new { canvasId }).FirstOrDefault();
        if (last is not null && at - last.EndedAt < (long)QuietGap.TotalMilliseconds && at - last.StartedAt < (long)Longest.TotalMilliseconds)
        {
            x.Execute("UPDATE canvas_history SET to_version=@version, ended_at=@at, authors=@authors, services=@services WHERE canvas_id=@canvasId AND from_version=@from",
                new { canvasId, from = last.FromVersion, version, at, authors = Add(last.Authors, author), services = Add(last.Services, service) });
            return;
        }
        x.Execute("INSERT INTO canvas_history(canvas_id, from_version, to_version, started_at, ended_at, authors, services) VALUES (@canvasId,@version,@version,@at,@at,@authors,@services)",
            new { canvasId, version, at, authors = Add("[]", author), services = Add("[]", service) });
    }

    /// <summary>A JSON list with <paramref name="item"/> at its end, unless it's null or already there.</summary>
    static string Add<T>(string list, T? item)
    {
        var items = JsonSerializer.Deserialize<List<T>>(list) ?? [];
        if (item is not null && !items.Contains(item)) items.Add(item);
        return JsonSerializer.Serialize(items);
    }

    /// <summary>One version of a canvas: the stream versions it spans (picking it shows <see cref="To"/>), when, and who changed it.</summary>
    public sealed record Version(int From, int To, long Start, long End, IReadOnlyList<long> By, IReadOnlyList<string> Services);

    /// <summary>A canvas's versions, newest first.</summary>
    public static IReadOnlyList<Version> Of(SqliteConnection c, long canvasId) =>
        c.Query<(long From, long To, long Start, long End, string Authors, string Services)>(
            "SELECT from_version, to_version, started_at, ended_at, authors, services FROM canvas_history WHERE canvas_id=@canvasId ORDER BY from_version DESC", new { canvasId })
        .Select(r => new Version((int)r.From, (int)r.To, r.Start, r.End, JsonSerializer.Deserialize<List<long>>(r.Authors) ?? [], JsonSerializer.Deserialize<List<string>>(r.Services) ?? []))
        .ToList();

    /// <summary>A document as it was at stream version <paramref name="version"/>: every edit recorded up to it (its DocumentEdited), merged. Read
    /// from the canvas's stream, since the Shared documents view keeps only the document now.</summary>
    public static byte[] DocumentAt(SqliteConnection c, long canvasId, int version)
    {
        var updates = c.Query<string>("SELECT data FROM events WHERE stream_id=@stream AND type='DocumentEdited' AND version<=@version ORDER BY version",
                new { stream = Canvases.Stream(canvasId), version })
            .SelectMany(data =>
            {
                using var json = JsonDocument.Parse(data);
                return json.RootElement.GetProperty("updates").EnumerateArray().Select(u => Convert.FromBase64String(u.GetString()!)).ToList();
            });
        return SharedDocuments.Merge(null, updates);
    }
}
