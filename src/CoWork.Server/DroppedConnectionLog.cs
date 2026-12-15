using Microsoft.AspNetCore.SignalR;

namespace CoWork.Server;

/// <summary>
/// Logs, as a warning, a runner's, sandbox's, pool's or canvas service's connection that closed with an error: it went quiet for longer than
/// its hub waits, or its transport failed. SignalR itself says so only at Debug, so a process dropped and reconnecting over and over would
/// otherwise leave nothing in the server's log. A connection closed cleanly (the process stopped) isn't logged.
/// </summary>
public sealed class DroppedConnectionLog(ILogger<DroppedConnectionLog> log) : IHubFilter
{
    public async Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        if (exception is not null)
            log.LogWarning("The server dropped {Who}'s connection {ConnectionId}: {Problem}", Who(context.Context.GetHttpContext()), context.Context.ConnectionId, exception.Message);
        await next(context, exception);
    }

    /// <summary>Who the connection was, from what the hubs' token check put in its items.</summary>
    static string Who(HttpContext? http) => http?.Items switch
    {
        { } i when i["canvasPackage"] is string package => $"canvas service {CanvasServices.NameOf(package)}",
        { } i when i["poolId"] is long pool => $"pool {pool}",
        { } i when i["sandboxId"] is { } sandbox => $"sandbox {sandbox}",
        { } i when i["agentId"] is { } agent => $"the runner of agent {agent}",
        _ => "a client",
    };
}
