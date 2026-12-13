using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

// Connections (docs/architecture/model/contexts/connections.c4; AGENTS.md, the Connections words): the company's accounts in outside services.
// Every service is a connection kind behind one interface, IConnectionKind, so nothing outside a kind's own file names a vendor: the git host
// kind for GitHub is GitHubConnections. The server keeps what an admin set up for a kind (its settings in ConnectionKindSetUp, its secret in
// ServerSecrets) and each connection (ConnectionAdded); a kind turns those into a connect page, what a connection reaches, and a short-lived
// credential for one resource.

/// <summary>One thing an admin enters to set a kind up, before its first connection: its id, label and hint. A secret field's value goes to
/// <see cref="ServerSecrets"/>, encrypted, and never into an event.</summary>
public sealed record KindField(string Id, string Label, string Hint, bool Secret = false, bool Multiline = false);

/// <summary>What an admin set up for a kind: its settings, and its secret (read from <see cref="ServerSecrets"/>; null when it can't be read).</summary>
public sealed record KindSetup(string Kind, IReadOnlyDictionary<string, string> Settings, string? Secret);

/// <summary>The account a connect page connected: its name in the service (lumen-labs) and the service's id for it (an installation's).</summary>
public sealed record ConnectedAccount(string Account, string ExternalId);

/// <summary>One thing a connection reaches: for a git host, a repository (<c>lumen-labs/checkout-app</c>) and its default branch.</summary>
public sealed record Resource(string Id, string Name, string? DefaultBranch, bool Private);

/// <summary>Read or write. Write includes read.</summary>
public enum AccessLevel { Read, Write }

/// <summary>A credential for one resource at one level, from the credential broker: a username and password for git's basic auth, and when it
/// stops working. Never the connection's secret itself.</summary>
public sealed record ShortLivedCredential(string Username, string Password, DateTimeOffset ExpiresAt);

/// <summary>Why a kind couldn't do something, in words an admin or an agent can act on.</summary>
public sealed class ConnectionException(string message) : Exception(message);

/// <summary>A connection as the Connections view has it.</summary>
public sealed class ConnectionRow
{
    public long Id { get; set; }
    public string Kind { get; set; } = "";
    public string Account { get; set; } = "";
    public string ExternalId { get; set; } = "";
    public long? AddedBy { get; set; }
    public long AddedAt { get; set; }
    public long? RemovedAt { get; set; }
}

/// <summary>A kind of connection: one service, and how CoWork connects to it as the company.</summary>
public interface IConnectionKind
{
    /// <summary>Its stored id (in ConnectionAdded): never changes.</summary>
    string Id { get; }
    /// <summary>Its name as people see it.</summary>
    string Name { get; }
    /// <summary>What Connect a service lists it under: <c>repository-host</c> for a git host.</summary>
    string Group { get; }
    /// <summary>One line on how it connects, under its name in Connect a service.</summary>
    string Description { get; }
    /// <summary>For a git host kind: the host agents' repository addresses name (they clone <c>https://{GitHost}/owner/repo</c>, and the git
    /// proxy serves it). Null for a kind that isn't a git host.</summary>
    string? GitHost { get; }
    /// <summary>What an admin enters once, before the kind's first connection.</summary>
    IReadOnlyList<KindField> SetupFields { get; }
    /// <summary>Why these settings won't do, or null.</summary>
    string? CheckSetup(IReadOnlyDictionary<string, string> settings, string? secret);
    /// <summary>Where an admin's browser goes to connect the company's account; the service sends it back to the connect callback with
    /// <paramref name="state"/>.</summary>
    string ConnectUrl(KindSetup setup, string state);
    /// <summary>The account the service connected, from what it sent the connect callback.</summary>
    Task<ConnectedAccount> CompleteAsync(KindSetup setup, IReadOnlyDictionary<string, string> callback, CancellationToken ct);
    /// <summary>What the connection reaches now (a query: no events).</summary>
    Task<IReadOnlyList<Resource>> ReachAsync(KindSetup setup, ConnectionRow connection, CancellationToken ct);
    /// <summary>A short-lived credential for one resource at one level, narrowed to it.</summary>
    Task<ShortLivedCredential> MintAsync(KindSetup setup, ConnectionRow connection, string resource, AccessLevel level, CancellationToken ct);
    /// <summary>For a git host kind: where a repository's git smart HTTP is, from its resource id.</summary>
    Uri GitUpstream(string resource);
}

/// <summary>Every connection kind this server has, and what admins set up for them.</summary>
public sealed class ConnectionKinds(IEnumerable<IConnectionKind> kinds, ServerSecrets secrets)
{
    readonly IReadOnlyList<IConnectionKind> _kinds = kinds.ToList();

    public IReadOnlyList<IConnectionKind> All => _kinds;
    public IConnectionKind? Find(string? id) => _kinds.FirstOrDefault(k => string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase));
    /// <summary>The git host kind that serves <paramref name="host"/> (github.com), if any.</summary>
    public IConnectionKind? ForGitHost(string host) => _kinds.FirstOrDefault(k => k.GitHost is { } h && string.Equals(h, host, StringComparison.OrdinalIgnoreCase));

    /// <summary>Where the kind's secret is kept in <see cref="ServerSecrets"/>.</summary>
    public static string SecretKey(string kind) => $"connection_kind_{kind}";

    /// <summary>What an admin set up for the kind, or null when nobody has yet.</summary>
    public KindSetup? Setup(SqliteConnection c, IConnectionKind kind)
    {
        var json = c.ExecuteScalar<string?>("SELECT settings FROM connection_kinds WHERE kind=@id", new { id = kind.Id });
        if (json is null) return null;
        var settings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        return new KindSetup(kind.Id, settings, secrets.Read(c, SecretKey(kind.Id)).Value);
    }

    /// <summary>The live connections, oldest first.</summary>
    public static List<ConnectionRow> Live(SqliteConnection c) =>
        c.Query<ConnectionRow>("SELECT * FROM connections WHERE removed_at IS NULL ORDER BY id").ToList();

    public static ConnectionRow? Get(SqliteConnection c, long id) => c.QueryFirstOrDefault<ConnectionRow>("SELECT * FROM connections WHERE id=@id", new { id });
}
