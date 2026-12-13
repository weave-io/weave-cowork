using System.Collections.Concurrent;

namespace CoWork.Server;

/// <summary>
/// The credential broker (Connections): a short-lived credential for one resource at one level, from the connection's kind (for GitHub, an
/// installation token narrowed to the repository and contents read or write, which GitHub makes valid for an hour). Never the connection's
/// secret itself. A credential is used again until five minutes before it stops working.
/// </summary>
public sealed class CredentialBroker(Db db, ConnectionKinds kinds)
{
    public static TimeSpan Margin = TimeSpan.FromMinutes(5);
    readonly ConcurrentDictionary<(long Connection, string Resource, AccessLevel Level), ShortLivedCredential> _minted = new();

    /// <exception cref="ConnectionException">The connection is gone, its kind isn't set up, or the service wouldn't mint one.</exception>
    public async Task<ShortLivedCredential> For(long connectionId, string resource, AccessLevel level, CancellationToken ct)
    {
        var key = (connectionId, resource.ToLowerInvariant(), level);
        if (_minted.TryGetValue(key, out var hit) && hit.ExpiresAt - DateTimeOffset.UtcNow > Margin) return hit;
        IConnectionKind kind; KindSetup setup; ConnectionRow connection;
        using (var c = db.Open())
        {
            connection = ConnectionKinds.Get(c, connectionId) is { RemovedAt: null } con ? con : throw new ConnectionException("That connection was removed.");
            kind = kinds.Find(connection.Kind) ?? throw new ConnectionException("This server doesn't know that kind of connection any more.");
            setup = kinds.Setup(c, kind) ?? throw new ConnectionException($"{kind.Name} isn't set up on this server.");
        }
        var minted = await kind.MintAsync(setup, connection, resource, level, ct);
        _minted[key] = minted;
        return minted;
    }

    /// <summary>A connection was removed: what was minted through it is forgotten (the service's own tokens run out within the hour).</summary>
    public void Forget(long connectionId) { foreach (var k in _minted.Keys.Where(k => k.Connection == connectionId)) _minted.TryRemove(k, out _); }
}
