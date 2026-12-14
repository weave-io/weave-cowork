using System.Net;
using CoWork.Contracts;

namespace CoWork.Runner.Tests.Runners;

/// <summary>A personal agent's runner says which build it is as it connects (ideas/version-and-updates, decision 7), in an optional header, so
/// the server can show it in Where agents run. A build that knows no version says nothing.</summary>
public class RunnerVersionTests
{
    static readonly BuildVersion BuiltOnTheSecondOfDecember = new("1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13", new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero));

    /// <summary>A stand-in server that turns every request away as a runner whose token no longer works, after writing down what it was sent.</summary>
    sealed class RefusingServer : HttpMessageHandler
    {
        public HttpRequestMessage? First;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            First ??= request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        }
    }

    static async Task<HttpRequestMessage> WhatTheRunnerSendsAsItConnects(BuildVersion build)
    {
        var server = new RefusingServer();
        await using var link = new ServerLink(new SavedAgent("http://lumen.example", 7, "notes", "runner-token"), "rosa-laptop", () => server, build: build) { Log = _ => { } };
        await link.ConnectAsync(CancellationToken.None);
        return server.First!;
    }

    [Fact]
    public async Task Connect_FromAStampedBuild_SaysItsCommitDateAndWorkspaceView()
    {
        var request = await WhatTheRunnerSendsAsItConnects(BuiltOnTheSecondOfDecember);

        Assert.Equal($"commit=1b7d3e0c2a4f6e8d0b1c3a5e7f9d2b4c6a8e0f13; date=2026-12-02T10:00:00Z; workspace-view={WorkspaceView.Version}",
            request.Headers.GetValues(RunnerVersion.Header).Single());
    }

    [Fact]
    public async Task Connect_FromABuildThatKnowsNoVersion_SaysNothingAboutIt()
    {
        var request = await WhatTheRunnerSendsAsItConnects(new BuildVersion(null, null));

        Assert.False(request.Headers.Contains(RunnerVersion.Header));
    }
}
