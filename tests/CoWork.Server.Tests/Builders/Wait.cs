namespace CoWork.Server.Tests;

/// <summary>Waits on a signal (a row, a message, a state), never on the clock alone, with a generous timeout.</summary>
public static class Wait
{
    public static async Task Until(Func<bool> done, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done()) { if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException("timed out waiting for " + what); await Task.Delay(25); }
    }

    public static async Task Until(Func<Task<bool>> done, string what, int seconds = 15)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!await done()) { if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException("timed out waiting for " + what); await Task.Delay(25); }
    }

    /// <summary>Waits for <paramref name="probe"/> to find something and returns it.</summary>
    public static async Task<T> For<T>(Func<T?> probe, string what = "it", int seconds = 15) where T : class
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            if (probe() is { } v) return v;
            if (DateTime.UtcNow > end) throw new Xunit.Sdk.XunitException("timed out waiting for " + what);
            await Task.Delay(25);
        }
    }
}
