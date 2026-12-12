using System.Net;
using System.Net.Http.Headers;
using System.Text;
using CoWork.Runner.Acp;

namespace CoWork.Runner.Tests.Runners;

/// <summary>The relay a personal agent's harness reaches CoWork's tools through: it takes the thread's own credential and calls CoWork's endpoint
/// with the runner's token and that thread, so the harness never holds the runner's token.</summary>
public class LocalMcpTests : IAsyncLifetime
{
    const string RunnerToken = "runner-token-of-reviewer";
    const string APing = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";

    /// <summary>CoWork's endpoint: remembers each call and answers it.</summary>
    sealed class AnEndpoint : HttpMessageHandler
    {
        public readonly List<(string? Auth, string? Thread, string Body)> Seen = new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            lock (Seen) Seen.Add((r.Headers.Authorization?.ToString(), r.Headers.TryGetValues("X-Cowork-Thread", out var t) ? t.First() : null, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}", Encoding.UTF8, "application/json") };
        }
    }

    readonly AnEndpoint _endpoint = new();
    readonly HttpClient _harness = new();
    LocalMcp _relay = null!;

    public Task InitializeAsync() { _relay = LocalMcp.Start("http://lumen.example/mcp", RunnerToken, _endpoint); return Task.CompletedTask; }
    public async Task DisposeAsync() { _harness.Dispose(); await _relay.DisposeAsync(); }

    /// <summary>The harness posts a ping to the relay, with this credential and naming this thread.</summary>
    async Task<HttpResponseMessage> HarnessCalls(string? credential, long? namesThread = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, _relay.Url) { Content = new StringContent(APing, Encoding.UTF8, "application/json") };
        if (credential is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        if (namesThread is { } t) req.Headers.TryAddWithoutValidation("X-Cowork-Thread", t.ToString());
        return await _harness.SendAsync(req);
    }

    [Fact]
    public void ThreadsCredential_IsNotTheRunnersToken() =>
        Assert.DoesNotContain(RunnerToken, _relay.CredentialFor(42));

    [Fact]
    public void TwoThreads_GetDifferentCredentials() =>
        Assert.NotEqual(_relay.CredentialFor(42), _relay.CredentialFor(43));

    [Fact]
    public void Relay_IsOnThisMachineOnly() =>
        Assert.StartsWith("http://127.0.0.1:", _relay.Url);

    [Fact]
    public async Task ACallWithTheThreadsCredential_ReachesCoworkWithTheRunnersTokenAndThatThread()
    {
        await HarnessCalls(_relay.CredentialFor(42));

        Assert.Equal(("Bearer " + RunnerToken, "42", APing), Assert.Single(_endpoint.Seen));
    }

    [Fact]
    public async Task ACallWithTheThreadsCredential_GetsCoworksAnswer()
    {
        var res = await HarnessCalls(_relay.CredentialFor(42));

        Assert.Equal((HttpStatusCode.OK, "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":{}}"), (res.StatusCode, await res.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task AHarnessNamingAnotherThread_StillOnlyReachesItsOwn()
    {
        _relay.CredentialFor(43);

        await HarnessCalls(_relay.CredentialFor(42), namesThread: 43);

        Assert.Equal("42", Assert.Single(_endpoint.Seen).Thread);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(RunnerToken)]
    [InlineData("cowork-local-made-up")]
    public async Task ACallWithoutAThreadsCredential_IsRefusedAndReachesNothing(string? credential)
    {
        var res = await HarnessCalls(credential);

        Assert.Equal((HttpStatusCode.Unauthorized, 0), (res.StatusCode, _endpoint.Seen.Count));
    }

    [Fact]
    public async Task ARevokedCredential_IsRefused()
    {
        var credential = _relay.CredentialFor(42);

        _relay.Revoke(42);

        Assert.Equal(HttpStatusCode.Unauthorized, (await HarnessCalls(credential)).StatusCode);
    }

    [Fact]
    public void AfterRevoking_TheThreadGetsANewCredential()
    {
        var old = _relay.CredentialFor(42);

        _relay.Revoke(42);

        Assert.NotEqual(old, _relay.CredentialFor(42));
    }
}
