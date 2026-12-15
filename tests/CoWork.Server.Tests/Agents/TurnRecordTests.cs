namespace CoWork.Server.Tests.Agents;

/// <summary>
/// What is recorded when a person mentions an agent: the post in the channel's stream; the task accepted and its first prompt taken in the task's
/// stream; the thread starting, the agent joining and its turn starting in the thread's stream; each saying who did it, on whose behalf and why.
/// </summary>
public class TurnRecordTests
{
    static readonly string[] TheTurnsStart = { "MessagePosted", "TaskAccepted", "ThreadStarted", "AgentJoinedThread", "TaskTookReply", "TurnStarted" };

    sealed record AMention(PersonalAgentWorld World, long Root, List<StoredEvent> Recorded) : IAsyncDisposable
    {
        public StoredEvent Posted => Recorded[0];
        public StoredEvent ThreadStarted => Recorded[2];
        public StoredEvent Took => Recorded[4];
        public StoredEvent TurnStarted => Recorded[5];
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
    public async Task Mention_OfAnAgent_IsRecordedAsThePostTheTaskTheThreadStartingTheAgentJoiningThePromptAndTheTurn()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(TheTurnsStart, m.Recorded.Select(e => e.Type));
    }

    [Fact]
    public async Task Mention_OfAnAgent_RecordsThePostInTheChannelsStreamTheTaskInItsOwnAndTheThreadInTheThreadsStream()
    {
        await using var m = await AlexMentionsReviewer();
        var task = $"task-{m.Root}-{m.World.Reviewer.AgentId}";

        Assert.Equal(new[] { $"channel-{m.World.Channel}", task, $"thread-{m.Root}", $"thread-{m.Root}", task, $"thread-{m.Root}" }, m.Recorded.Select(e => e.StreamId));
    }

    [Fact]
    public async Task Mention_OfAnAgent_VersionsTheThreadsStreamFromOne()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(new[] { 1, 2, 3 }, m.Recorded.Where(e => e.StreamId == $"thread-{m.Root}").Select(e => e.Version));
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
    public async Task TaskTookReply_IsOnBehalfOfWhoeverWroteIt()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.World.Alex.Id, m.Took.OnBehalfOf);
    }

    [Fact]
    public async Task TaskTookReply_PointsAtThePostWithNoCopyOfItsText()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal((m.Root, false), (m.Took.Data.GetProperty("postId").GetInt64(), m.Took.Data.TryGetProperty("text", out _)));
    }

    /// <summary>Rule 4: a message reaches a harness session saying who is speaking, and the turn records exactly what was sent.</summary>
    [Fact]
    public async Task TurnStarted_RecordsThePromptSaidByWhoIsSpeaking()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.StartsWith("<cowork-message from=\"@alex\"", m.TurnStarted.Data.GetProperty("prompt").GetString());
    }

    /// <summary>One id per turn: the delivery and the turn it starts share it.</summary>
    [Fact]
    public async Task TurnStarted_SharesTheDeliverysTurnId()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.False(string.IsNullOrEmpty(m.Took.Correlation));
        Assert.Equal(m.Took.Correlation, m.TurnStarted.Correlation);
    }

    [Fact]
    public async Task TurnStarted_IsCausedByTheReplyTheTaskTook()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(m.Took.Position, m.TurnStarted.Causation);
    }

    [Fact]
    public async Task TurnStarted_IsTheAgentsOnBehalfOfWhoeverMentionedIt()
    {
        await using var m = await AlexMentionsReviewer();

        Assert.Equal(((long?)m.World.Reviewer.AgentId, (long?)m.World.Alex.Id), (m.TurnStarted.ActorId, m.TurnStarted.OnBehalfOf));
    }
}
