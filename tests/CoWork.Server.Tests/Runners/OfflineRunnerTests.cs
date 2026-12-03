using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Runners;

/// <summary>A mention while a personal agent's runner is offline waits for it, and the runner catches up when it connects.</summary>
public class OfflineRunnerTests
{
    /// <summary>Alex asks reviewer something while its runner isn't connected.</summary>
    static async Task<(PersonalAgentWorld W, long Thread)> AMentionWhileTheRunnerIsOffline()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp(connected: false);
        var thread = (await w.Alex.Post(w.Channel, "@reviewer are you there?")).GetProperty("id").GetInt64();
        return (w, thread);
    }

    static async Task<JsonElement> ReviewerInThread(PersonalAgentWorld w, long thread) =>
        (await w.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("agents")[0];

    [Fact]
    public async Task Thread_WhenTheRunnerIsOffline_ShowsTheAgentOffline()
    {
        var (w, thread) = await AMentionWhileTheRunnerIsOffline();
        await using var _ = w;

        var reviewer = await ReviewerInThread(w, thread);

        Assert.False(reviewer.GetProperty("online").GetBoolean());
    }

    [Fact]
    public async Task Mention_WhileTheRunnerIsOffline_IsQueued()
    {
        var (w, thread) = await AMentionWhileTheRunnerIsOffline();
        await using var _ = w;

        var reviewer = await ReviewerInThread(w, thread);

        Assert.Equal(1, reviewer.GetProperty("queued").GetInt32());
    }

    [Fact]
    public async Task Connect_WithAMentionWaiting_DeliversIt()
    {
        var (w, _) = await AMentionWhileTheRunnerIsOffline();
        await using var __ = w;

        await w.Reviewer.Connect();

        Assert.Contains("are you there?", (await w.Reviewer.NextDelivery()).Text);
    }
}
