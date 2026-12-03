using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// An agent's answer is stored in segments (AgentReplied): closed at each tool call and at the end of the turn, and, while text keeps coming,
/// every few seconds too. The posts the app reads follow the events.
/// </summary>
public class AnswerSegmentTests
{
    sealed record AnAnswer(PersonalAgentWorld World, long Root) : IAsyncDisposable
    {
        public List<JsonElement> Segments => World.App.Events("AgentReplied").Select(e => e.Data).ToList();
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex says hi to reviewer; it answers "Let me " "look.", reads README.md, then "It's an app." and ends its turn.</summary>
    static async Task<AnAnswer> AnAnswerAroundAToolCall()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "Let me "); await w.Reviewer.Say(root, "look.");
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolStart, null, "t1", "read", "read", "running"));
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolUpdate, null, "t1", "README.md", null, null));
        await w.Reviewer.Conn!.InvokeAsync("Stream", new StreamEvent(root, StreamKinds.ToolEnd, null, "t1", null, null, "completed"));
        await w.Reviewer.Say(root, "It's an app."); await w.Reviewer.End(root);
        return new AnAnswer(w, root);
    }

    static string Text(IEnumerable<JsonElement> segments) => string.Concat(segments.Select(d => d.GetProperty("text").GetString()));

    [Fact]
    public async Task Answer_AroundAToolCall_IsRecordedAsSegmentsClosedAtTheToolCallAndTheEnd()
    {
        await using var a = await AnAnswerAroundAToolCall();

        using var c = a.World.App.Sql();
        var types = c.Query<string>("SELECT type FROM events WHERE stream_id=@s ORDER BY position", new { s = $"thread-{a.Root}" }).SkipWhile(t => t != "TurnStarted");
        Assert.Equal(new[] { "TurnStarted", "AgentReplied", "AgentReplied", "ToolCallStarted", "ToolCallDetailed", "ToolCallFinished", "AgentReplied", "AgentReplied", "TurnEnded" }, types);
    }

    [Fact]
    public async Task Answer_BeforeAToolCall_IsWhatWasSaidBeforeIt()
    {
        await using var a = await AnAnswerAroundAToolCall();

        Assert.Equal("Let me look.", Text(a.Segments.Take(2)));
    }

    [Fact]
    public async Task Answer_BeforeAToolCall_IsClosedAtTheToolCall()
    {
        await using var a = await AnAnswerAroundAToolCall();

        Assert.Equal(new[] { false, true }, a.Segments.Take(2).Select(d => d.GetProperty("complete").GetBoolean()));
    }

    [Fact]
    public async Task Answer_AfterTheToolCall_IsWhatWasSaidAfterIt()
    {
        await using var a = await AnAnswerAroundAToolCall();

        Assert.Equal("It's an app.", Text(a.Segments.Skip(2)));
    }

    [Fact]
    public async Task Answer_AtTheEndOfTheTurn_IsClosed()
    {
        await using var a = await AnAnswerAroundAToolCall();

        Assert.True(a.Segments[^1].GetProperty("complete").GetBoolean());
    }

    [Fact]
    public async Task Thread_AfterAnAnswerAroundAToolCall_ShowsTheTextAndTheToolCallInOrder()
    {
        await using var a = await AnAnswerAroundAToolCall();

        var thread = await a.World.Alex.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{a.Root}");

        Assert.Equal(new[] { "Let me look.", "README.md", "It's an app." }, thread.GetProperty("replies").EnumerateArray().Select(x => x.GetProperty("body").GetString()));
    }

    /// <summary>Every post row the app reads came from an event: it carries the position of the last one that changed it.</summary>
    [Fact]
    public async Task Posts_AfterAnAnswer_EachCarryThePositionOfAnEvent()
    {
        await using var a = await AnAnswerAroundAToolCall();

        using var c = a.World.App.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE position=0"));
    }

    [Fact]
    public async Task TurnEnded_LeavesNoOpenTurn()
    {
        await using var a = await AnAnswerAroundAToolCall();

        using var c = a.World.App.Sql();
        Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns"));
    }

    // ---- text that keeps coming ----

    /// <summary>Stores what keeps coming every 150 ms instead of every few seconds while <paramref name="body"/> runs.</summary>
    static async Task WithAShortFlushInterval(Func<Task> body)
    {
        var old = Dispatcher.FlushIntervalMs; Dispatcher.FlushIntervalMs = 150;
        try { await body(); } finally { Dispatcher.FlushIntervalMs = old; }
    }

    /// <summary>Alex says hi; reviewer says "one " (stored at once, so the post exists for anyone who catches up) and then "two " (stored by
    /// the timer, as the turn has not ended); returns once the second segment is stored.</summary>
    static async Task<AnAnswer> AnAnswerStillComing()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "one ");
        await w.Reviewer.Say(root, "two ");
        await Wait.For(() => w.App.Events("AgentReplied").Skip(1).FirstOrDefault());
        return new AnAnswer(w, root);
    }

    static T TheAnswerPosts<T>(AnAnswer a, string column) { using var c = a.World.App.Sql(); return c.ExecuteScalar<T>($"SELECT {column} FROM posts WHERE kind='text' AND thread_id=@root", new { root = a.Root })!; }

    [Fact]
    public Task AgentReplied_WhileTextKeepsComing_IsStoredBeforeTheTurnEnds() => WithAShortFlushInterval(async () =>
    {
        await using var a = await AnAnswerStillComing();

        Assert.Equal("two ", a.Segments[1].GetProperty("text").GetString());
    });

    [Fact]
    public Task Post_WhileTextKeepsComing_HoldsEverythingStoredSoFar() => WithAShortFlushInterval(async () =>
    {
        await using var a = await AnAnswerStillComing();

        Assert.Equal("one two ", TheAnswerPosts<string>(a, "body"));
    });

    [Fact]
    public Task Post_WhileTextKeepsComing_IsStreaming() => WithAShortFlushInterval(async () =>
    {
        await using var a = await AnAnswerStillComing();

        Assert.Equal(1, TheAnswerPosts<int>(a, "streaming"));
    });

    [Fact]
    public Task Post_WhenTheTurnEnds_IsNoLongerStreaming() => WithAShortFlushInterval(async () =>
    {
        await using var a = await AnAnswerStillComing();

        await a.World.Reviewer.End(a.Root);

        Assert.Equal(0, TheAnswerPosts<int>(a, "streaming"));
    });
}
