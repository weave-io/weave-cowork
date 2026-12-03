using System.Net.Http.Headers;
using System.Net.Http.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Sandboxing;

/// <summary>What several sandboxing tests start from, in the researcher's world (<see cref="TeamAgentWorld"/>).</summary>
public static class SandboxBuilders
{
    /// <summary><paramref name="who"/> mentions the researcher, the pool reports the sandbox running and the runner inside connects.</summary>
    public static async Task<(long Thread, SandboxSpec Spec, FakeSandbox Box)> ARunningSandbox(this TeamAgentWorld w, Person who, string text)
    {
        var (thread, create) = await w.Ask(who, text);
        var box = await w.Start(create.Spec);
        return (thread, create.Spec, box);
    }

    /// <summary>A running sandbox whose runner has the message: its turn is open.</summary>
    public static async Task<(long Thread, SandboxSpec Spec, FakeSandbox Box)> ASandboxInATurn(this TeamAgentWorld w, Person who, string text)
    {
        var (thread, spec, box) = await w.ARunningSandbox(who, text);
        await box.NextDelivery();
        return (thread, spec, box);
    }

    /// <summary>The server asks the pool to suspend the sandbox (as its idle clock would) and returns the pool's command.</summary>
    public static async Task<SuspendSandbox> AskToSuspend(this TeamAgentWorld w, SandboxSpec spec)
    {
        await w.App.Services.GetRequiredService<Sandboxes>().Suspend(Sandboxes.Parse(spec.SandboxId)!.Value, "idle", 0);
        return await w.Pool.Next<SuspendSandbox>();
    }

    /// <summary>The server asks the pool to suspend the sandbox and the pool reports it suspended (its volume kept).</summary>
    public static async Task Suspended(this TeamAgentWorld w, SandboxSpec spec) =>
        await w.Pool.Report((await w.AskToSuspend(spec)).SandboxId, SandboxStates.Suspended);

    public static int Count(this TeamAgentWorld w, string sql, object? args = null) => w.App.Sql().ExecuteScalar<int>(sql, args);

    public static T? Scalar<T>(this TeamAgentWorld w, string sql, object? args = null) => w.App.Sql().ExecuteScalar<T>(sql, args);

    /// <summary>How many messages wait for the researcher in <paramref name="thread"/>.</summary>
    public static int QueuedIn(this TeamAgentWorld w, long thread) => w.Count(Deliveries.QueuedIn, new { agentId = w.ResearcherId, stream = $"thread-{thread}" });

    /// <summary>A client that calls the server with a bearer token (a thread token, a pool token, a runner token).</summary>
    public static HttpClient ClientWith(this TestApp app, string token)
    {
        var http = app.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    /// <summary>Alex sets the server's model provider to a pretend one (127 tokens and $0.0012 a call).</summary>
    public static async Task<FakeUpstream> AModelProvider(this TeamAgentWorld w, string apiKey = "sk-x")
    {
        var up = await FakeUpstream.Start();
        (await w.Alex.Http.PutAsJsonAsync("/api/settings/models", new { kind = "openai-compatible", baseUrl = up.BaseUrl, apiKey })).EnsureSuccessStatusCode();
        return up;
    }

    /// <summary>A streamed chat completion through the gateway.</summary>
    public static Task<HttpResponseMessage> CallModel(this HttpClient gateway) =>
        gateway.PostAsJsonAsync("/gateway/v1/chat/completions", new { model = "claude-haiku-4.5", stream = true, messages = new[] { new { role = "user", content = "hi" } } });
}
