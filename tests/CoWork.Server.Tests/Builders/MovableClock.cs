namespace CoWork.Server.Tests;

/// <summary>A clock a test moves on by hand (what an automation's window, its hourly limit and how long runs are kept are measured by), so a
/// test that needs half an hour to pass doesn't wait for it.</summary>
public sealed class MovableClock : TimeProvider
{
    DateTimeOffset _at = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => _at;
    public void Pass(TimeSpan by) => _at += by;
    public long Ms => _at.ToUnixTimeMilliseconds();
}
