using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoWork.Server.Tests;

/// <summary>What a test server logs, kept to read back: give <see cref="Into"/> to a <see cref="TestApp"/>'s services.</summary>
public sealed class CapturedLog : ILoggerProvider
{
    public readonly ConcurrentQueue<(LogLevel Level, string Category, string Message)> Entries = new();

    public void Into(IServiceCollection services) => services.AddSingleton<ILoggerProvider>(this);

    /// <summary>The messages logged at <paramref name="level"/>, in order.</summary>
    public IReadOnlyList<string> At(LogLevel level) => Entries.Where(e => e.Level == level).Select(e => e.Message).ToList();

    public ILogger CreateLogger(string category) => new Logger(this, category);
    public void Dispose() { }

    sealed class Logger(CapturedLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(level)) log.Entries.Enqueue((level, category, formatter(state, exception)));
        }
    }
}
