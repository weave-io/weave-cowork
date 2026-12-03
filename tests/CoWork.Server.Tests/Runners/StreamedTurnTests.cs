using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Runners;

/// <summary>What a runner streams during a turn (text deltas, a tool's start, update and end, the turn's end) becomes the thread's replies, and
/// browsers in the channel hear it as it happens.</summary>
public class StreamedTurnTests
{
    /// <summary>Alex asks reviewer; it answers "Hel" + "lo", reads README.md (the detail arrives in a later update), says "Done." and ends its
    /// turn. Returns the thread's replies as Rosa reads them.</summary>
    static async Task<List<JsonElement>> AStreamedTurnWithATool(PersonalAgentWorld w)
    {
        var thread = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        var runner = w.Reviewer;
        await runner.NextDelivery();
        await runner.Say(thread, "Hel"); await runner.Say(thread, "lo");
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolUpdate, null, "t1", "README.md", null, null));
        await runner.Conn!.InvokeAsync("Stream", new StreamEvent(thread, StreamKinds.ToolEnd, null, "t1", null, null, "completed"));
        await runner.Say(thread, "Done."); await runner.End(thread);
        return (await w.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{thread}")).GetProperty("replies").EnumerateArray().ToList();
    }

    [Fact]
    public async Task StreamedTurn_BecomesTextToolAndTextReplies()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var replies = await AStreamedTurnWithATool(w);

        Assert.Equal(new[] { "text", "tool", "text" }, replies.Select(x => x.GetProperty("kind").GetString()).ToArray());
    }

    [Fact]
    public async Task TextDeltas_BecomeOneReply()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var replies = await AStreamedTurnWithATool(w);

        Assert.Equal("Hello", replies[0].GetProperty("body").GetString());
    }

    [Fact]
    public async Task ToolEnd_MarksTheToolRowCompleted()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var replies = await AStreamedTurnWithATool(w);

        Assert.Equal("completed", replies[1].GetProperty("meta").GetProperty("status").GetString());
    }

    /// <summary>An update fills in the row; it doesn't end the tool.</summary>
    [Fact]
    public async Task ToolUpdate_FillsInTheToolRowsDetail()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var replies = await AStreamedTurnWithATool(w);

        Assert.Equal("README.md", replies[1].GetProperty("body").GetString());
    }

    [Fact]
    public async Task TurnEnd_LeavesNoReplyStreaming()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var replies = await AStreamedTurnWithATool(w);

        Assert.All(replies, x => Assert.False(x.GetProperty("streaming").GetBoolean()));
    }

    [Fact]
    public async Task TextDelta_IsSentOnceToBrowsersInTheChannel()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await using var hub = w.Rosa.Hub();
        var deltas = new List<string>();
        hub.On<JsonElement>("post-delta", p => { lock (deltas) deltas.Add(p.GetProperty("text").GetString()!); });
        await hub.StartAsync();

        await AStreamedTurnWithATool(w);

        await Wait.Until(() => { lock (deltas) return deltas.Contains("lo"); }, "the delta \"lo\"");
        lock (deltas) Assert.Equal("lo", Assert.Single(deltas, d => d == "lo"));
    }

    [Fact]
    public async Task ToolStart_IsSentToBrowsersAsANewPost()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        await using var hub = w.Rosa.Hub();
        var created = new List<string>();
        hub.On<JsonElement>("post-created", p => { lock (created) created.Add(p.GetProperty("kind").GetString()!); });
        await hub.StartAsync();

        await AStreamedTurnWithATool(w);

        await Wait.Until(() => { lock (created) return created.Contains("tool"); }, "a tool post");
        lock (created) Assert.Contains("tool", created);
    }
}
