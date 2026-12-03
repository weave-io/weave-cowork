using Dapper;

namespace CoWork.Server.Tests.Agents;

/// <summary>
/// A turn that started and never ended (the server stopped mid-answer) is interrupted when the server starts again: the half answer stays,
/// stops streaming, and the thread says the answer was cut off. The next start doesn't interrupt it again.
/// </summary>
public class InterruptedTurnTests
{
    sealed record AServerThatStoppedMidAnswer(PersonalAgentWorld World, long Root) : IAsyncDisposable
    {
        /// <summary>A second server starts on the same database (the first one's work stops there).</summary>
        public TestApp StartAgain() { var again = new TestApp(existingDb: World.App.DbPath); _ = again.Server; return again; }
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex says hi to reviewer, which has said "Half an ans" when the server "crashes".</summary>
    static async Task<AServerThatStoppedMidAnswer> AServerStoppedMidAnswer()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer hi")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        await w.Reviewer.Say(root, "Half an ans");
        return new AServerThatStoppedMidAnswer(w, root);
    }

    static T Scalar<T>(TestApp app, string sql) { using var c = app.Sql(); return c.ExecuteScalar<T>(sql)!; }

    /// <summary>What the start below has to undo.</summary>
    [Fact]
    public async Task Post_OfAHalfAnswer_IsStreaming()
    {
        await using var s = await AServerStoppedMidAnswer();

        Assert.Equal(1, Scalar<int>(s.World.App, "SELECT COUNT(*) FROM posts WHERE streaming=1"));
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_RecordsTurnInterruptedInItsThread()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Equal($"thread-{s.Root}", again.Events("TurnInterrupted").Single().StreamId);
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_InterruptsThatTurn()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Equal(again.Events("TurnStarted").Single().Correlation, again.Events("TurnInterrupted").Single().Correlation);
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_StopsItsPostStreaming()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Equal(0, Scalar<int>(again, "SELECT COUNT(*) FROM posts WHERE streaming=1"));
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_KeepsTheHalfAnswer()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Equal("Half an ans", Scalar<string>(again, "SELECT body FROM posts WHERE kind='text' AND thread_id IS NOT NULL"));
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_SaysInTheThreadTheAnswerWasCutOff()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Contains("cut off", Scalar<string>(again, "SELECT body FROM posts WHERE kind='notice'"));
    }

    [Fact]
    public async Task Start_WithATurnThatNeverEnded_LeavesNoOpenTurn()
    {
        await using var s = await AServerStoppedMidAnswer();

        using var again = s.StartAgain();

        Assert.Equal(0, Scalar<int>(again, "SELECT COUNT(*) FROM open_turns"));
    }

    [Fact]
    public async Task Start_AfterTheTurnWasInterrupted_DoesNotInterruptItAgain()
    {
        await using var s = await AServerStoppedMidAnswer();
        using var again = s.StartAgain();

        using var third = s.StartAgain();

        Assert.Single(third.Events("TurnInterrupted"));
    }
}
