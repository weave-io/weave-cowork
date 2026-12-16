using Dapper;
using Microsoft.Data.Sqlite;

namespace CoWork.Server;

// Connections (docs/architecture/model/contexts/connections.c4; AGENTS.md, the Connections words): the company's accounts in outside services.
// Every service is a connection kind behind one interface, IConnectionKind, so nothing outside a kind's own file names a vendor: the git host
// kind for GitHub is GitHubConnections, and every other service is a connection package's kind (PackageKind; Linear's ships with CoWork). The server keeps what an admin set up for a kind (its settings in ConnectionKindSetUp, its secret in
// ServerSecrets) and each connection (ConnectionAdded); a kind turns those into a connect page, what a connection reaches, and a short-lived
// credential for one resource.

/// <summary>One thing an admin enters to set a kind up, before its first connection: its id, label and hint. A secret field's value goes to
/// <see cref="ServerSecrets"/>, encrypted, and never into an event.</summary>
public sealed record KindField(string Id, string Label, string Hint, bool Secret = false, bool Multiline = false);

/// <summary>What an admin set up for a kind: its settings, and its secret (read from <see cref="ServerSecrets"/>; null when it can't be read).</summary>
public sealed record KindSetup(string Kind, IReadOnlyDictionary<string, string> Settings, string? Secret);

/// <summary>The account a connect page connected: its name in the service (lumen-labs) and the service's id for it (an installation's, a
/// workspace's). <see cref="Secret"/> is the connection's own secret when the kind keeps one (a refresh token): it goes to
/// <see cref="ConnectionSecrets"/>, encrypted, and never into an event.</summary>
public sealed record ConnectedAccount(string Account, string ExternalId, string? Secret = null);

/// <summary>One thing a connection reaches: for a git host, a repository (<c>lumen-labs/checkout-app</c>) and its default branch; for a tool, one
/// of its resources (a Linear team: its id, its name, and the <see cref="Key"/> its issue identifiers start with, LUM in LUM-142).</summary>
public sealed record Resource(string Id, string Name, string? DefaultBranch, bool Private, string? Key = null)
{
    /// <summary>The id of a tool connection's account-wide resource: everything in its account that names no other resource (Linear's projects
    /// and documents), when its package declares one. No service gives a resource this id.</summary>
    public const string AccountWideId = "account-wide";
    public static readonly Resource AccountWide = new(AccountWideId, "account-wide", null, false);
    public bool IsAccountWide => Id == AccountWideId;
}

/// <summary>How people read a tool's resources: "Linear · Checkout team", "Linear · account-wide".</summary>
public static class ToolResources
{
    /// <summary>What <paramref name="kind"/>'s connection reaches, with its account-wide resource last when its package declares one.</summary>
    public static IReadOnlyList<Resource> WithAccountWide(this IToolKind kind, IReadOnlyList<Resource> reach) =>
        kind.AccountWide is null || reach.Any(r => r.IsAccountWide) ? reach : [.. reach, Resource.AccountWide];

    /// <summary>"Checkout team", or "account-wide".</summary>
    public static string Named(this IToolKind kind, string resource, string? name) =>
        resource == Resource.AccountWideId ? "account-wide" : $"{name ?? resource} {kind.ResourceNoun.One}";

    /// <summary>"the Checkout team", or "what names no team in Linear", for "read …", "write to …".</summary>
    public static string The(this IToolKind kind, string resource, string? name) =>
        resource == Resource.AccountWideId ? $"what names no {kind.ResourceNoun.One} in {kind.Name}" : $"the {name ?? resource} {kind.ResourceNoun.One}";
}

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

/// <summary>A tool call as the tool gateway sees it: the tool's name, its arguments, and what the tool's own server says of it
/// (<c>readOnlyHint</c>, when it says anything).</summary>
public sealed record ToolCall(string Tool, System.Text.Json.Nodes.JsonObject Arguments, bool? ReadOnlyHint = null);

/// <summary>What a tool call touches, as its kind reads it: the resources it names as the call wrote them (a team's key, name or id; LUM from
/// LUM-142), whether it writes, and whether it names something the kind can't place (an issue by its internal id), so it can't tell which
/// resource it is in.
/// <see cref="PlacedByService"/>: the kind can't tell from the call, and its connection service says which resources it touches (Place).
/// <see cref="AlwaysAsks"/>: the tool asks whoever answers for the agent even where the project may use it (a connection service's tool
/// declared with <c>asks</c>): only access allowed in this task lets it through.
/// <see cref="Lookups"/>: values the kind places by asking its service first (a file's id → its shared drive).</summary>
public sealed record ToolCallScope(IReadOnlyList<string> Named, bool Writes, bool Unclear = false, bool PlacedByService = false, bool AlwaysAsks = false,
    IReadOnlyList<(string Value, PackageLookup Lookup)>? Lookups = null);

/// <summary>What a tool's result showed, after the gateway left out what the task may not read: the text, how many items were left out, and
/// the resources a whole result was about when it was about one the task can't read (asking for it is then the answer).</summary>
public sealed record FilteredResult(string Text, int LeftOut, IReadOnlyList<string> RefusedFor);

/// <summary>
/// A connection kind for a tool with a hosted MCP server (the tool gateway's side of a kind). Each tool's kind knows how its calls name a
/// resource (decided 14 December 2026: tool scope is per resource, a Linear team, enforced by each tool's connection kind), which calls write,
/// which text fields say who asked, and how its results name resources, so the gateway can check each call against the task's access.
/// </summary>
public interface IToolKind : IConnectionKind
{
    /// <summary>The service's own hosted MCP servers, by their names in its package (one for Linear; docs and drive for Google Docs); none for a
    /// kind whose connection service carries out its tools.</summary>
    IReadOnlyList<PackageMcpServer> McpServers { get; }
    /// <summary>How an agent names something in one of its resources, for the gateway's instructions ("an issue like LUM-142"), or null.</summary>
    string? Example { get; }
    /// <summary>What its account-wide resource stands for ("projects, documents …: what names no team"), or null when it has none.</summary>
    string? AccountWide { get; }
    /// <summary>A token for the connection, as the company (an app acting as itself), for the MCP server's <c>Authorization: Bearer</c>.
    /// <paramref name="renew"/>: the last one was refused, so get a new one.</summary>
    Task<ShortLivedCredential> TokenAsync(KindSetup setup, ConnectionRow connection, bool renew, CancellationToken ct);
    /// <summary>What the call touches: the resources it names and whether it writes (the tool's <c>readOnlyHint</c> first, else the kind's list).</summary>
    ToolCallScope Scope(ToolCall call);
    /// <summary>The resource a call's name for it means (a key, a name, an id), among what the connection reaches; null when none.</summary>
    Resource? Resolve(string named, IReadOnlyList<Resource> reach);
    /// <summary>The call's arguments with <paramref name="line"/> (who asked) added to the text fields the kind knows people read (a comment's
    /// body, a new issue's description); unchanged for any other call.</summary>
    System.Text.Json.Nodes.JsonObject Attribute(ToolCall call, string line);
    /// <summary>What the call would do, for an ask's title: "comment on LUM-142".</summary>
    string Describe(ToolCall call);
    /// <summary>What the call would write that people read (a comment's body), for whoever answers its ask; null when it writes none.</summary>
    string? Text(ToolCall call);
    /// <summary>What the call did, for the thread's row: "Commented on LUM-142".</summary>
    string Done(ToolCall call);
    /// <summary>A result's text with what names a resource the task may not read left out (<paramref name="mayRead"/> takes a resource's id).</summary>
    FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead);
}

/// <summary>A kind of connection: one service, and how CoWork connects to it as the company.</summary>
public interface IConnectionKind
{
    /// <summary>Its stored id (in ConnectionAdded): never changes.</summary>
    string Id { get; }
    /// <summary>Its name as people see it.</summary>
    string Name { get; }
    /// <summary>What Connect a service lists it under: <c>repository-host</c> for a git host, <c>tool</c> for a connection package's kind.</summary>
    string Group { get; }
    /// <summary>What one thing it reaches is called, singular and plural: repository, team.</summary>
    (string One, string Many) ResourceNoun { get; }
    /// <summary>What an admin does in the service before setting the kind up, in a sentence; <c>{callback}</c> stands for the server's connect
    /// callback address, which the service has to know.</summary>
    string SetupNote { get; }
    /// <summary>One line on a connection in the Connections dialog: what it is in the service and how it acts.</summary>
    string Summary(ConnectionRow connection);
    /// <summary>One line on how it connects, under its name in Connect a service.</summary>
    string Description { get; }
    /// <summary>For a git host kind: the host agents' repository addresses name (they clone <c>https://{GitHost}/owner/repo</c>, and the git
    /// proxy serves it). Null for a kind that isn't a git host.</summary>
    string? GitHost { get; }
    /// <summary>What an admin enters once, before the kind's first connection.</summary>
    IReadOnlyList<KindField> SetupFields { get; }
    /// <summary>Why these settings won't do, or null.</summary>
    string? CheckSetup(IReadOnlyDictionary<string, string> settings, string? secret);
    /// <summary>Where an admin's browser goes to connect the company's account; the service sends it back to the connect callback,
    /// <paramref name="callback"/>, with <paramref name="state"/>.</summary>
    string ConnectUrl(KindSetup setup, string state, string callback);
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
public sealed class ConnectionKinds(IEnumerable<IConnectionKind> builtIn, ConnectionPackages packages, ServerSecrets secrets)
{
    readonly IReadOnlyList<IConnectionKind> _builtIn = builtIn.ToList();

    /// <summary>The kinds built into the server (the git host kinds), then those the connection packages declare (installed ones come and go).</summary>
    public IReadOnlyList<IConnectionKind> All => [.. _builtIn, .. packages.Kinds];
    /// <summary>Whether a kind is built into the server (a git host), so no package may take its id.</summary>
    public bool IsBuiltIn(string id) => _builtIn.Any(k => string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase));
    public IConnectionKind? Find(string? id) => All.FirstOrDefault(k => string.Equals(k.Id, id, StringComparison.OrdinalIgnoreCase));
    /// <summary>The git host kind that serves <paramref name="host"/> (github.com), if any.</summary>
    public IConnectionKind? ForGitHost(string host) => All.FirstOrDefault(k => k.GitHost is { } h && string.Equals(h, host, StringComparison.OrdinalIgnoreCase));

    /// <summary>Where the kind's secret is kept in <see cref="ServerSecrets"/>.</summary>
    public static string SecretKey(string kind) => $"connection_kind_{kind}";
    /// <summary>Where a connection's own secret (a refresh token) is kept in <see cref="ServerSecrets"/>.</summary>
    public static string ConnectionSecretKey(long connectionId) => $"connection_{connectionId}";

    /// <summary>What an admin set up for the kind, or null when nobody has yet.</summary>
    public KindSetup? Setup(SqliteConnection c, IConnectionKind kind)
    {
        var json = c.ExecuteScalar<string?>("SELECT settings FROM connection_kinds WHERE kind=@id", new { id = kind.Id });
        // a kind with nothing to set up (a connection service keeps its own credential) is always set up
        if (json is null) return kind.SetupFields.Count == 0 ? new KindSetup(kind.Id, new Dictionary<string, string>(), "") : null;
        var settings = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new();
        return new KindSetup(kind.Id, settings, secrets.Read(c, SecretKey(kind.Id)).Value);
    }

    /// <summary>The live connections, oldest first.</summary>
    public static List<ConnectionRow> Live(SqliteConnection c) =>
        c.Query<ConnectionRow>("SELECT * FROM connections WHERE removed_at IS NULL ORDER BY id").ToList();

    public static ConnectionRow? Get(SqliteConnection c, long id) => c.QueryFirstOrDefault<ConnectionRow>("SELECT * FROM connections WHERE id=@id", new { id });
}
