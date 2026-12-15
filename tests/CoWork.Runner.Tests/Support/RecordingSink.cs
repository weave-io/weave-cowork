using CoWork.Contracts;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Support;

/// <summary>A stand-in for the server's end of a runner: keeps every event the adapter streams, answers permission requests with
/// <see cref="Answer"/>, and lets a test wait for a turn to end (on a signal, not the clock).</summary>
public sealed class RecordingSink : IRunnerSink
{
    static readonly TimeSpan Generous = TimeSpan.FromSeconds(30);
    readonly object _gate = new();
    readonly List<StreamEvent> _events = new();
    readonly TaskCompletionSource<PermissionRequestMsg> _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The option chosen for every permission request (null: deny).</summary>
    public string? Answer { get; init; } = "allow";

    public IReadOnlyList<StreamEvent> Events { get { lock (_gate) return _events.ToList(); } }

    public Task Stream(StreamEvent e)
    {
        TaskCompletionSource changed;
        lock (_gate) { _events.Add(e); changed = _changed; _changed = new(TaskCreationOptions.RunContinuationsAsynchronously); }
        changed.TrySetResult();
        return Task.CompletedTask;
    }

    public Task<string?> AskPermission(PermissionRequestMsg r) { _asked.TrySetResult(r); return Task.FromResult(Answer); }

    /// <summary>The files the server has for this runner, by id (a file sent with a message).</summary>
    public Dictionary<string, string> Files { get; } = new();
    public Task<Stream?> FetchFile(long threadId, string fileId) =>
        Task.FromResult<Stream?>(Files.TryGetValue(fileId, out var text) ? new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text)) : null);

    /// <summary>The permission request the harness made, once it has made it.</summary>
    public Task<PermissionRequestMsg> PermissionAsked() => _asked.Task.WaitAsync(Generous);

    /// <summary>Waits until <paramref name="turns"/> turns of the thread have ended.</summary>
    public async Task TurnEnded(long thread, int turns = 1)
    {
        using var cts = new CancellationTokenSource(Generous);
        while (true)
        {
            Task next;
            lock (_gate)
            {
                if (_events.Count(e => e.ThreadId == thread && e.Kind == StreamKinds.TurnEnded) >= turns) return;
                next = _changed.Task;
            }
            await next.WaitAsync(cts.Token);
        }
    }

    /// <summary>Waits until the agent has said <paramref name="text"/> in the thread.</summary>
    public async Task Saw(long thread, string text)
    {
        using var cts = new CancellationTokenSource(Generous);
        while (true)
        {
            Task next;
            lock (_gate)
            {
                if (string.Concat(_events.Where(e => e.ThreadId == thread && e.Kind == StreamKinds.Text).Select(e => e.Text)).Contains(text)) return;
                next = _changed.Task;
            }
            await next.WaitAsync(cts.Token);
        }
    }

    /// <summary>Delivers a message and waits for its turn to end (events reach the sink through the adapter's queue after Deliver returns).</summary>
    public async Task Turn(AcpAdapter adapter, DeliverMessage m)
    {
        var before = Events.Count(e => e.ThreadId == m.ThreadId && e.Kind == StreamKinds.TurnEnded);
        await adapter.Deliver(m);
        await TurnEnded(m.ThreadId, before + 1);
    }

    /// <summary>Everything the agent said in a thread, in one string.</summary>
    public string Said(long thread) => string.Concat(Texts(thread));
    /// <summary>The text event at <paramref name="index"/> in a thread.</summary>
    public string Said(long thread, int index) => Texts(thread).ElementAt(index);
    public string LastSaid(long thread) => Texts(thread).Last();
    IEnumerable<string> Texts(long thread) => Events.Where(e => e.ThreadId == thread && e.Kind == StreamKinds.Text).Select(e => e.Text!);
}
