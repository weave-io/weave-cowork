using System.Text.Json;

namespace CoWork.Contracts;

// ---- the canvas protocol (pluggable canvas, slice 5) ----------------------------------------------------------------------------------------
// What the server and a canvas service say to each other. A canvas service is a canvas package's own process: it shows something outside
// CoWork (a forge, a tracker) in canvases of its package's kinds, and keeps that system's credentials to itself. Like a pool, it connects out:
// it enrols once with a one-time code an admin got when they installed its package, then connects to the canvas hub with a token the server
// keeps only as a hash. Its view is still the package's frame, drawn from the canvas's state; the service only gives that state and carries
// out the package's actions.

/// <summary>
/// The canvas protocol's names and its version. <see cref="Version"/> goes up when a message changes in a way an older side can't read; a
/// service says which version it speaks when it declares itself, and the server refuses one it doesn't know, saying which it speaks.
/// <see cref="Features"/> is what this server offers: a service uses only what's in the list it's answered with.
/// </summary>
public static class CanvasProtocol
{
    /// <summary>1: Declare, Open, Act, Close, PushState, Outcome.</summary>
    public const int Version = 1;
    public const string Hub = "/hubs/canvas";
    public const string EnrolRoute = "/api/canvas-services/enrol";

    /// <summary>Service → server, first, on every connection: <see cref="CanvasServiceDeclare"/>, answered with <see cref="CanvasServiceDeclared"/>.</summary>
    public const string Declare = "Declare";
    /// <summary>Server → service: <see cref="CanvasServiceOpen"/>, answered (a client result) with <see cref="CanvasServiceState"/>: the state the canvas
    /// should show now. Sent when a canvas of its kinds opens, and for every open one each time the service connects.</summary>
    public const string Open = "Open";
    /// <summary>Server → service: <see cref="CanvasServiceAct"/>, once per action; the service answers later with <see cref="Outcome"/>.</summary>
    public const string Act = "Act";
    /// <summary>Server → service: <see cref="CanvasServiceClose"/>; nothing is answered.</summary>
    public const string Close = "Close";
    /// <summary>Service → server: <see cref="CanvasServicePush"/>, answered with <see cref="CanvasServicePushed"/>.</summary>
    public const string PushState = "PushState";
    /// <summary>Service → server: <see cref="CanvasServiceOutcome"/>, what an action came to.</summary>
    public const string Outcome = "Outcome";
    /// <summary>Server → service: its token no longer works (its package was removed).</summary>
    public const string Revoked = "Revoked";

    public static readonly string[] Features = ["open", "act", "close", "push-state"];

    /// <summary>How long the hub waits to hear from a service before it drops the connection. A service needn't do anything to stay
    /// connected: every SignalR client pings by itself every 15 s unless told otherwise, half of this. A service that lowers its client's
    /// server timeout should know the hub pings it every 3 s.</summary>
    public static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(30);
}

/// <summary>A canvas service trades its one-time code for a token. <see cref="Host"/> is where it runs, for the admin's list.</summary>
public record CanvasServiceEnrolRequest(string Code, string Host);
/// <summary><see cref="Name"/> is how people see the service: its package's id and "-service" (forge-service).</summary>
public record CanvasServiceEnrolResponse(string PackageId, string Name, string Token, int Protocol = CanvasProtocol.Version);

/// <summary>Service → server: the protocol version it speaks and the canvas.json it serves, which must be the one the admin installed.</summary>
public record CanvasServiceDeclare(int Protocol, JsonElement Manifest);
/// <summary>Server → service: whether it may serve (and if not, why, in words people read), the version the server speaks and what it offers.</summary>
public record CanvasServiceDeclared(bool Ok, string? Problem, int Protocol, string[] Features);

/// <summary>A member, as a service hears of them: who opened a canvas, who asked for an action, and for whom an agent acted.</summary>
public record CanvasServiceMember(long Id, string Handle, string Name, bool Agent);

/// <summary>Server → service: a canvas of <see cref="Kind"/> is open, with this input, at <see cref="Version"/>; answer with the state it should
/// show now. The answer is recorded against <see cref="Version"/>: a state the service pushed meanwhile stands.</summary>
public record CanvasServiceOpen(long CanvasId, string Kind, JsonElement Input, CanvasServiceMember? By, int Version, int Protocol = CanvasProtocol.Version);
/// <summary>Service → server, the answer to Open: the canvas's state now (checked against the kind's state schema), or why there's none.</summary>
public record CanvasServiceState(JsonElement? State, string? Problem = null);

/// <summary>Server → service: carry out an allowed action, once. <see cref="RequestId"/> is what its <see cref="CanvasServiceOutcome"/> names.
/// <see cref="OnBehalfOf"/> is the person an agent acted for, and <see cref="AllowedBy"/> whoever allowed an action that asks.</summary>
public record CanvasServiceAct(long CanvasId, string RequestId, string Kind, string Action, JsonElement Input, JsonElement Canvas, CanvasServiceMember? By,
    CanvasServiceMember? OnBehalfOf, CanvasServiceMember? AllowedBy, int Protocol = CanvasProtocol.Version);
/// <summary>Server → service: the canvas closed.</summary>
public record CanvasServiceClose(long CanvasId, int Protocol = CanvasProtocol.Version);

/// <summary>Service → server: a change to one of its canvases' state, a JSON Patch against the version it last had.</summary>
public record CanvasServicePush(long CanvasId, JsonElement Patch, int IfVersion);
/// <summary>Server → service: the canvas's version now, or why the change was refused; <see cref="Stale"/>: its <c>IfVersion</c> wasn't the
/// canvas's version, which is <see cref="Version"/>, so make the change against that.</summary>
public record CanvasServicePushed(bool Ok, int Version, string? Problem = null, bool Stale = false);

/// <summary>Service → server: what an action came to, in words the agent and people read.</summary>
public record CanvasServiceOutcome(long CanvasId, string RequestId, bool Ok, string Text);
