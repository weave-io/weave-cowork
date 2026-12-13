namespace CoWork.Server;

/// <summary>
/// The inline projection of the connection streams: <c>connections</c> (Connections: each connection and whether it's live) from
/// <c>connection-{id}</c>, and <c>connection_kinds</c> (what an admin set up for a kind) from <c>connection-kind-{kind}</c>.
/// </summary>
public sealed class ConnectionProjection : IInlineProjection
{
    public void Apply(ProjectionContext x, StoredEvent e)
    {
        switch (e.Type)
        {
            case "ConnectionKindSetUp":
                x.Execute("INSERT OR REPLACE INTO connection_kinds(kind, settings, set_up_by, set_up_at) VALUES (@kind,@settings,@by,@at)",
                    new { kind = e.Str("kind"), settings = e.Data.GetProperty("settings").GetRawText(), by = e.ActorId, at = e.OccurredAt });
                break;
            case "ConnectionAdded":
                x.Execute("INSERT INTO connections(id, kind, account, external_id, added_by, added_at) VALUES (@id,@kind,@account,@ext,@by,@at)",
                    new { id = e.Long("connectionId"), kind = e.Str("kind"), account = e.Str("account"), ext = e.Str("externalId"), by = e.ActorId, at = e.OccurredAt });
                break;
            case "ConnectionRemoved":
                x.Execute("UPDATE connections SET removed_at=@at, removed_by=@by WHERE id=@id", new { id = e.Long("connectionId"), at = e.OccurredAt, by = e.ActorId });
                break;
        }
    }
}

/// <summary>A repository's address as people write it, taken apart: https://github.com/lumen-labs/checkout-app(.git),
/// git@github.com:lumen-labs/checkout-app.git or ssh://git@github.com/lumen-labs/checkout-app. Anything else (a path on a machine) is null.</summary>
public sealed record GitAddress(string Host, string Path)
{
    public static GitAddress? Parse(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Contains("..")) return null;
        url = url.Trim();
        string host, path;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" or "ssh" or "git" && u.Host.Length > 0)
        { host = u.Host; path = u.AbsolutePath; }
        else if (System.Text.RegularExpressions.Regex.Match(url, @"^(?:[\w.-]+@)?([\w.-]+\.[\w-]+):(?!//)(.+)$") is { Success: true } scp)
        { host = scp.Groups[1].Value; path = scp.Groups[2].Value; }
        else return null;
        path = path.Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        return path.Count(ch => ch == '/') == 1 && !path.Contains("..") ? new GitAddress(host.ToLowerInvariant(), path) : null;
    }
}
