using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>What the log recorded, as the store reads it.</summary>
public static class RecordedEvents
{
    /// <summary>The events of the given types, in the order of the log.</summary>
    public static List<StoredEvent> Events(this TestApp app, params string[] types) =>
        app.Services.GetRequiredService<IEventStore>().ReadAll(0, int.MaxValue).Where(e => types.Contains(e.Type)).ToList();

    /// <summary>Waits until the log has an event of <paramref name="type"/> (e.g. RunnerConnected, which a runner's connection
    /// can return before the server has recorded).</summary>
    public static Task UntilRecorded(this TestApp app, string type) => Wait.Until(() => app.Events(type).Count > 0, type + " to be recorded");
}
