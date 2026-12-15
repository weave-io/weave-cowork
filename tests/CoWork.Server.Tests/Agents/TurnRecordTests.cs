namespace CoWork.Server.Tests.Agents;

/// <summary>
/// What is recorded when a person mentions an agent: the post in the channel's stream, then in the thread's stream the thread starting, the
/// agent joining, the message delivered and the agent's turn starting, each saying who did it, on whose behalf and why.
/// </summary>
public class TurnRecordTests
{
    static readonly string[] TheTurnsStart = { "MessagePosted", "ThreadStarted", "AgentJoinedThread", "MessageDelivered", "TurnStarted" };

    sealed record AMention(PersonalAgentWorld World, long Root, List<StoredEvent> Recorded) : IAsyncDisposable
    {
        public StoredEvent Posted => Recorded[0];
        public StoredEvent ThreadStarted => Recorded[1];
        public StoredEvent Delivered => Recorded[3];
        public StoredEvent TurnStarted => Recorded[4];
        public ValueTask DisposeAsync() => World.DisposeAsync();
    }

    /// <summary>Alex asks reviewer what the repository does, and reviewer's runner is sent it.</summary>
    static async Task<AMention> AlexMentionsReviewer()
    {
        var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = (await w.Alex.Post(w.Channel, "@reviewer what does this repository do?")).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        return new AMention(w, root, w.App.Events(TheTurnsStart));
    }

    [Fact]
    public async Task Mention_OfAnAgent_IsRecordedAsThePostTheThreadStartingTheAgentJoiningTheDeliveryAndTheTurn()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(TheTurnsStart, m.Recorded.Select(e => e.Type));
    }

    [Fact]
    public async Task Mention_OfAnAgent_RecordsThePostInTheChannelsStreamAndTheRestInTheThreadsStream()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(new[] { $"channel-{m.World.Channel}", $"thread-{m.Root}", $"thread-{m.Root}", $"thread-{m.Root}", $"thread-{m.Root}" }, m.Recorded.Select(e => e.StreamId));
    }

    [Fact]
    public async Task Mention_OfAnAgent_VersionsTheThreadsStreamFromOne()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(new[] { 1, 2, 3, 4 }, m.Recorded.Skip(1).Select(e => e.Version));
    }

    [Fact]
    public async Task MessagePosted_HasTheCallerAsItsActor()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.World.Alex.Id, m.Posted.ActorId);
    }

    [Fact]
    public async Task TaskAccepted_IsCausedByTheMention()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.Posted.Position, m.World.App.Events("TaskAccepted").Single().Causation);
    }

    [Fact]
    public async Task MessageDelivered_IsOnBehalfOfWhoeverWroteIt()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.World.Alex.Id, m.Delivered.OnBehalfOf);
    }

    /// <summary>Rule 4: a message reaches a harness session saying who is speaking.</summary>
    [Fact]
    public async Task MessageDelivered_WrapsTheTextSayingWhoIsSpeaking()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Contains("<cowork-message from=\"@alex\"", m.Delivered.Data.GetProperty("text").GetString());
    }

    /// <summary>One id per turn: the delivery and the turn it starts share it.</summary>
    [Fact]
    public async Task TurnStarted_SharesTheDeliverysTurnId()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.False(string.IsNullOrEmpty(m.Delivered.Correlation));
        Assert.Equal(m.Delivered.Correlation, m.TurnStarted.Correlation);
    }

    [Fact]
    public async Task TurnStarted_IsCausedByTheDelivery()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.Delivered.Position, m.TurnStarted.Causation);
    }

    [Fact]
    public async Task TurnStarted_IsTheAgentsOnBehalfOfWhoeverMentionedIt()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(((long?)m.World.Reviewer.AgentId, (long?)m.World.Alex.Id), (m.TurnStarted.ActorId, m.TurnStarted.OnBehalfOf));
    }
}
