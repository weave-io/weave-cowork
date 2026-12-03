using CoWork.Contracts;
using static CoWork.Server.Tests.Artifacts.ArtifactWorld;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A personal agent showing files from its worktree: reviewer, Alex's personal agent, works on a thread Alex started in #checkout-app
/// (the researcher's world, so a pool's token is at hand). It calls CoWork's tools with its runner's token for that thread.</summary>
sealed record ReviewerThread(TeamAgentWorld W, FakeRunner Reviewer, long Thread) : IAsyncDisposable
{
    public static async Task<ReviewerThread> AlexAsksForATable()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var reviewer = await FakeRunner.Enrol(w.App, w.Alex, "reviewer");
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Channel}/members/{reviewer.AgentId}", null)).EnsureSuccessStatusCode();
        await reviewer.Connect();
        var thread = (await w.Alex.Post(w.Channel, "@reviewer show me the providers as a table")).GetProperty("id").GetInt64();
        await reviewer.NextDelivery();
        return new ReviewerThread(w, reviewer, thread);
    }

    /// <summary>reviewer calls cowork_show for <paramref name="path"/>; returns the pending call and what its runner is asked to collect.</summary>
    public async Task<(Task<(string Text, bool Error)> Call, CollectArtifact Collect)> Show(object args)
    {
        var call = McpCall.Tool(W.App, Reviewer.Token, "cowork_show", args, Thread);
        return (call, await NextCollect(Reviewer.Collects));
    }

    public Task<HttpResponseMessage> Upload(CollectArtifact collect, string path, string entry, params (string Path, byte[] Bytes)[] files) =>
        ArtifactWorld.Upload(W.App, Reviewer.Token, Thread, collect.RequestId, path, entry, files);

    /// <summary>reviewer shows data/providers.csv as a card; its runner uploads it.</summary>
    public async Task<(string Text, bool Error)> ShowTheProvidersCsv()
    {
        var (call, collect) = await Show(new { path = "data/providers.csv", open = "card" });
        (await Upload(collect, "data/providers.csv", "providers.csv", ("providers.csv", Utf8("Provider,Partial refunds\nTallyrate,per line\n")))).EnsureSuccessStatusCode();
        return await call;
    }

    public async ValueTask DisposeAsync() { await Reviewer.DisposeAsync(); await W.DisposeAsync(); }
}
