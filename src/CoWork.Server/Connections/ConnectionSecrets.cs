namespace CoWork.Server;

/// <summary>
/// A connection's own secret, for a kind that keeps one per connection (a tool's refresh token, which the service hands back when the company's
/// account is connected and replaces each time it is used). Kept in <see cref="ServerSecrets"/>, encrypted under the server's key ring and
/// bound to the connection, never in an event. The kind's own secret (an app's private key, an OAuth client's secret) is its setup's.
/// </summary>
public sealed class ConnectionSecrets(Db db, IEventStore store, ServerSecrets secrets)
{
    /// <summary>The connection's secret, or null when it has none or this server's key ring can't read it.</summary>
    public string? Read(long connectionId)
    {
        using var c = db.Open();
        return secrets.Read(c, ConnectionKinds.ConnectionSecretKey(connectionId)).Value;
    }

    /// <summary>Keeps <paramref name="value"/> as the connection's secret, replacing the one before (a refresh token that was used).</summary>
    public void Save(long connectionId, string value)
    {
        var key = ConnectionKinds.ConnectionSecretKey(connectionId);
        var sealedValue = secrets.Protect(key, value);
        store.Append(d => { ServerSecrets.Write(d, key, sealedValue); return Array.Empty<NewEvent>(); });
    }

    /// <summary>The value, encrypted, for a decision that writes it with the event that adds the connection.</summary>
    public string Protect(long connectionId, string value) => secrets.Protect(ConnectionKinds.ConnectionSecretKey(connectionId), value);
}
