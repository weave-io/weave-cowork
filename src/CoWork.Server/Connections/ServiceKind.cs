using System.Text.Json.Nodes;

namespace CoWork.Server;

/// <summary>A connection kind a connection package declares: over a hosted MCP server (<see cref="PackageKind"/>) or carried out by the package's
/// own connection service (<see cref="ServiceKind"/>).</summary>
public interface IPackageKind : IToolKind
{
    ConnectionPackage Package { get; }
}

/// <summary>
/// A service kind (Connections; connection packages, slice 2): one kind for every package with <c>"service": true</c>. Its connection service
/// holds its own credential for the system it reaches, so there's nothing for an admin to set up: connecting asks the service which account it
/// acts as (Account), and what a connection reaches is what the service says it reaches (Reach). Its tools are the ones its package declares.
/// </summary>
public sealed class ServiceKind(ConnectionPackage package, ConnectionServices services) : IPackageKind
{
    readonly PackageRules _rules = new(package);

    public ConnectionPackage Package => package;
    public string Id => package.Id;
    public string Name => package.Title;
    public string Group => "tool";
    public string Description => package.Says;
    public string? GitHost => null;
    public (string One, string Many) ResourceNoun => (package.Resource.One, package.Resource.Many);
    public string SetupNote => package.SetupNote;
    public string Summary(ConnectionRow connection) => package.Connected.Replace("{account}", connection.Account);
    public string? Example => package.Resource.Example;
    public string? AccountWide => package.Resource.AccountWide;
    /// <summary>A service kind has no MCP server of its own: the tool gateway hands its calls to its connection service.</summary>
    public Uri McpUrl => throw new NotSupportedException($"{Name}'s tools are carried out by {package.ServiceName}, not an MCP server.");

    public IReadOnlyList<KindField> SetupFields => [];
    public string? CheckSetup(IReadOnlyDictionary<string, string> settings, string? secret) => null;

    /// <summary>Nothing to sign in to: the admin's browser comes straight back to the connect callback, which asks the service.</summary>
    public string ConnectUrl(KindSetup setup, string state, string callback) => $"{callback}?state={Uri.EscapeDataString(state)}";

    public Task<ConnectedAccount> CompleteAsync(KindSetup setup, IReadOnlyDictionary<string, string> callback, CancellationToken ct) => services.AccountAsync(Id, ct);

    public Task<IReadOnlyList<Resource>> ReachAsync(KindSetup setup, ConnectionRow connection, CancellationToken ct) => services.ReachAsync(Id, ct);

    /// <summary>CoWork holds no credential for a service kind: its service keeps its own.</summary>
    public Task<ShortLivedCredential> MintAsync(KindSetup setup, ConnectionRow connection, string resource, AccessLevel level, CancellationToken ct) =>
        Task.FromResult(new ShortLivedCredential("", "", DateTimeOffset.MaxValue));
    public Task<ShortLivedCredential> TokenAsync(KindSetup setup, ConnectionRow connection, bool renew, CancellationToken ct) => MintAsync(setup, connection, "*", AccessLevel.Read, ct);
    public Uri GitUpstream(string resource) => throw new NotSupportedException($"{Name} isn't a git host.");

    /// <summary>The tool its package declares by that name, or null: a service kind has only the tools its package declares.</summary>
    public PackageTool? Tool(string name) => package.Tools?.FirstOrDefault(t => t.Name == name);

    /// <summary>The tools as MCP lists them, from the package's declarations: what a sandbox's harness sees (readOnlyHint: it doesn't write).</summary>
    public JsonArray ListTools() => new((package.Tools ?? []).Select(t => (JsonNode)new JsonObject
    {
        ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Input.DeepClone(),
        ["annotations"] = new JsonObject { ["readOnlyHint"] = !t.Writes, ["destructiveHint"] = t.Writes },
    }).ToArray());

    /// <summary>What a call touches, from its tool's declaration: the resource its argument names (a missing one makes a write unclear), or
    /// that the service says (Place); whether it writes; and whether it always asks.</summary>
    public ToolCallScope Scope(ToolCall call)
    {
        if (Tool(call.Tool) is not { } tool) return new ToolCallScope([], true, Unclear: true);
        if (tool.PlacedByService) return new ToolCallScope([], tool.Writes, PlacedByService: true, AlwaysAsks: tool.Asks);
        if (tool.Resource is null) return new ToolCallScope([], tool.Writes, AlwaysAsks: tool.Asks);
        var named = call.Arguments[tool.Resource] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;
        return new ToolCallScope(named is null ? [] : [named], tool.Writes, Unclear: named is null, AlwaysAsks: tool.Asks);
    }
    public Resource? Resolve(string named, IReadOnlyList<Resource> reach) => _rules.Resolve(named, reach);
    public JsonObject Attribute(ToolCall call, string line) => _rules.Attribute(call, line);
    public string Describe(ToolCall call) => _rules.Describe(call);
    public string? Text(ToolCall call) => _rules.Text(call);
    public string Done(ToolCall call) => _rules.Done(call);
    public FilteredResult Filter(string text, IReadOnlyList<Resource> reach, Func<string, bool> mayRead) => _rules.Filter(text, reach, mayRead);
}
