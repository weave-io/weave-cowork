using System.Text.Json;

namespace CoWork.Contracts;

// ---- the connection protocol (connection packages, slice 2) --------------------------------------------------------------------------------
// What the server and a connection service say to each other. A connection service is a connection package's own process, for a service
// with no hosted MCP server (an in-house system): it carries out the package's tools with its own credential for that system, which never
// reaches CoWork or a sandbox. Like a pool and a canvas service, it connects out: it enrols once with a one-time code an admin got when they
// installed its package, then connects to the connection hub with a token the server keeps only as a hash. CoWork stays the one door: it
// checks every call against the task's access, asks whoever answers for the agent, and adds who asked before the call reaches the service.
// Events in from a service (an issue assigned to an agent) are not in version 1 (decided 15 December 2026).

/// <summary>
/// The connection protocol's names and its version. <see cref="Version"/> goes up when a message changes in a way an older side can't read; a
/// service says which version it speaks when it declares itself, and the server refuses one it doesn't know, saying which it speaks.
/// <see cref="Features"/> is what this server asks of services: a service uses only what's in the list it's answered with.
/// </summary>
public static class ConnectionProtocol
{
    /// <summary>1: Declare; Account, Reach, Place, Call.</summary>
    public const int Version = 1;
    public const string Hub = "/hubs/connections";
    public const string EnrolRoute = "/api/connection-services/enrol";

    /// <summary>Service → server, first, on every connection: <see cref="ConnectionServiceDeclare"/>, answered with <see cref="ConnectionServiceDeclared"/>.</summary>
    public const string Declare = "Declare";
    /// <summary>Server → service (a client result): <see cref="ConnectionServiceAccountRequest"/>, answered with <see cref="ConnectionServiceAccount"/>:
    /// the account it acts as in the system it reaches.</summary>
    public const string Account = "Account";
    /// <summary>Server → service (a client result): <see cref="ConnectionServiceReachRequest"/>, answered with <see cref="ConnectionServiceReach"/>:
    /// the resources it reaches.</summary>
    public const string Reach = "Reach";
    /// <summary>Server → service (a client result): <see cref="ConnectionServicePlace"/>, answered with <see cref="ConnectionServicePlaced"/>: which
    /// resources a call touches, for a tool its package declares with <c>"resource": { "lookup": "service" }</c>.</summary>
    public const string Place = "Place";
    /// <summary>Server → service (a client result): <see cref="ConnectionServiceCall"/>, a call CoWork allowed, answered with
    /// <see cref="ConnectionServiceResult"/>.</summary>
    public const string Call = "Call";
    /// <summary>Server → service: its token no longer works (its package was removed).</summary>
    public const string Revoked = "Revoked";

    public static readonly string[] Features = ["account", "reach", "place", "call"];

    /// <summary>How long the hub waits to hear from a service before it drops the connection; every SignalR client pings by itself every 15 s.</summary>
    public static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(30);
}

/// <summary>A connection service trades its one-time code for a token. <see cref="Host"/> is where it runs, for the admin's list.</summary>
public record ConnectionServiceEnrolRequest(string Code, string Host);
/// <summary><see cref="Name"/> is how people see the service: its package's id and "-service" (ledger-service).</summary>
public record ConnectionServiceEnrolResponse(string PackageId, string Name, string Token, int Protocol = ConnectionProtocol.Version);

/// <summary>Service → server: the protocol version it speaks and the connection.json it serves, which must be the one the admin installed.</summary>
public record ConnectionServiceDeclare(int Protocol, JsonElement Manifest);
/// <summary>Server → service: whether it may serve (and if not, why, in words people read), the version the server speaks and what it asks of it.</summary>
public record ConnectionServiceDeclared(bool Ok, string? Problem, int Protocol, string[] Features);

/// <summary>Server → service: which account do you act as?</summary>
public record ConnectionServiceAccountRequest(int Protocol = ConnectionProtocol.Version);
/// <summary>Service → server: the account it acts as (Lumen Labs' Ledger, as svc-cowork): its name and the system's id for it; or why it can't say.</summary>
public record ConnectionServiceAccount(string? Name, string? Id, string? Problem = null);

/// <summary>Server → service: what do you reach?</summary>
public record ConnectionServiceReachRequest(int Protocol = ConnectionProtocol.Version);
/// <summary>One resource a service reaches: its id, its name as people read it, and an optional short key.</summary>
public record ConnectionServiceResource(string Id, string Name, string? Key = null);
/// <summary>Service → server: the resources it reaches, or why it can't say.</summary>
public record ConnectionServiceReach(ConnectionServiceResource[]? Resources, string? Problem = null);

/// <summary>Server → service: which resources would this call touch? Nothing is carried out.</summary>
public record ConnectionServicePlace(string Tool, JsonElement Arguments, int Protocol = ConnectionProtocol.Version);
/// <summary>Service → server: the ids of the resources the call touches (none: CoWork can't place it, and refuses a write), or why it can't say.</summary>
public record ConnectionServicePlaced(string[]? Resources, string? Problem = null);

/// <summary>A member, as a service hears of them: the agent that called, and the person it worked for.</summary>
public record ConnectionServiceMember(long Id, string Handle, string Name, bool Agent);

/// <summary>Server → service: carry out a call CoWork allowed. <see cref="Arguments"/> already say who asked, where the package declared it.
/// <see cref="Task"/> names the thread the agent works in; <see cref="OnBehalfOf"/> is whom it worked for.</summary>
public record ConnectionServiceCall(string Tool, JsonElement Arguments, long Task, ConnectionServiceMember? Agent, ConnectionServiceMember? OnBehalfOf,
    int Protocol = ConnectionProtocol.Version);
/// <summary>Service → server: what the call came to. <see cref="Text"/> is what the agent reads; <see cref="Items"/>, when the answer is a list,
/// are its items, each with a <c>resource</c> (an id it reaches), so CoWork leaves out what the task can't read. <see cref="Ok"/> false: it
/// didn't happen, and <see cref="Text"/> says why.</summary>
public record ConnectionServiceResult(bool Ok, string? Text, JsonElement? Items = null);
