using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests;

/// <summary>What the log recorded, as the store reads it.</summary>
public static class RecordedEvents
{
    /// <summary>The events of the given types, in the order of the log.</summary>
    public static List<StoredEvent> Events(this TestApp app, params string[] types) =>
        app.Services.GetRequiredService<IEventStore>().ReadAll(0, int.MaxValue).Where(e => types.Contains(e.Type)).ToList();
}
