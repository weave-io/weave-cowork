using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.EventStore;

/// <summary>
/// The event store: one log, positions numbered across it and versions per stream, an expected version so two writers on one stream can't
/// both win, a batch that commits whole or not at all, events in a batch naming an earlier one as their cause, and subscribers that hear
/// each commit in order.
/// </summary>
public class EventStoreTests
{
    static IEventStore StoreOf(TestApp app) => app.Services.GetRequiredService<IEventStore>();

    /// <summary>A batch whose second event the store rejects (MessagePosted for a channel that doesn't exist).</summary>
    static NewEvent[] ABatchWithARejectedEvent() =>
        new[] { new NewEvent("s", "C", new { }), new NewEvent("thread-1", "MessagePosted", new { postId = 1, channelId = 999, threadId = (long?)null, body = "x" }, 1) };

    static IReadOnlyList<StoredEvent> AppendOneTwoAndOther(IEventStore store) =>
        store.Append(new[] { new NewEvent("s-1", "One", new { n = 1 }), new NewEvent("s-2", "Other", new { n = 2 }), new NewEvent("s-1", "Two", new { n = 3 }, 7, 8, "turn", 99) });

    [Fact]
    public void Append_ToTwoStreams_VersionsEachStreamFromOne()
    {
        using var app = new TestApp();

        var appended = AppendOneTwoAndOther(StoreOf(app));

        Assert.Equal(new[] { 1, 1, 2 }, appended.Select(e => e.Version));
    }

    [Fact]
    public void Append_ABatch_NumbersPositionsAcrossTheWholeLog()
    {
        using var app = new TestApp();

        var appended = AppendOneTwoAndOther(StoreOf(app));

        Assert.Equal(appended[0].Position + 1, appended[1].Position);
    }

    [Fact]
    public void Append_WithWhoAndWhy_StoresTheActorOnBehalfOfCorrelationAndCausation()
    {
        using var app = new TestApp();

        var appended = AppendOneTwoAndOther(StoreOf(app));

        Assert.Equal((7L, 8L, "turn", 99L), (appended[2].ActorId, appended[2].OnBehalfOf, appended[2].Correlation, appended[2].Causation));
    }

    [Fact]
    public void ReadStream_ReturnsTheStreamsEventsInOrder()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        AppendOneTwoAndOther(store);

        var read = store.ReadStream("s-1");

        Assert.Equal(new[] { "One", "Two" }, read.Select(e => e.Type));
    }

    [Fact]
    public void ReadStream_AfterAVersion_ReturnsOnlyLaterEvents()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        AppendOneTwoAndOther(store);

        var read = store.ReadStream("s-1", afterVersion: 1);

        Assert.Equal(new[] { "Two" }, read.Select(e => e.Type));
    }

    [Fact]
    public void ReadAll_AfterAPosition_ReturnsEveryStreamsLaterEventsInOrder()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        var appended = AppendOneTwoAndOther(store);

        var read = store.ReadAll(appended[0].Position);

        Assert.Equal(new[] { "Other", "Two" }, read.Select(e => e.Type));
    }

    [Fact]
    public void Head_IsThePositionOfTheLastEvent()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        var appended = AppendOneTwoAndOther(store);

        var head = store.Head();

        Assert.Equal(appended[2].Position, head);
    }

    [Fact]
    public void Append_AnEventCausedByAnEarlierOneInItsBatch_RecordsThatEventsPositionAsItsCause()
    {
        using var app = new TestApp();

        var appended = StoreOf(app).Append(new[] { new NewEvent("s", "A", new { }), new NewEvent("s", "B", new { }, CausedByIndex: 0) });

        Assert.Equal(appended[0].Position, appended[1].Causation);
    }

    [Fact]
    public void Append_ExpectingAVersionAnotherWriterAlreadyMoved_ThrowsConcurrencyException()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        store.Append(new[] { new NewEvent("s", "A", new { }, ExpectedVersion: 0) });

        var second = () => store.Append(new[] { new NewEvent("s", "B", new { }, ExpectedVersion: 0) });

        Assert.Throws<ConcurrencyException>(second);
    }

    [Fact]
    public void Append_ExpectingTheStreamsCurrentVersion_IsStored()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        store.Append(new[] { new NewEvent("s", "A", new { }, ExpectedVersion: 0) });

        store.Append(new[] { new NewEvent("s", "B", new { }, ExpectedVersion: 1) });

        Assert.Equal(2, store.ReadStream("s").Count);
    }

    [Fact]
    public void Append_WhenAnEventInTheBatchIsRejected_Throws()
    {
        using var app = new TestApp(); var store = StoreOf(app);

        var append = () => store.Append(ABatchWithARejectedEvent());

        Assert.ThrowsAny<Exception>(append);
    }

    [Fact]
    public void Append_WhenAnEventInTheBatchIsRejected_WritesNoneOfTheBatch()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        store.Append(new[] { new NewEvent("s", "A", new { }), new NewEvent("s", "B", new { }) });

        Record.Exception(() => store.Append(ABatchWithARejectedEvent()));

        Assert.Equal(new[] { "A", "B" }, store.ReadStream("s").Select(e => e.Type));
    }

    [Fact]
    public void Subscribe_WhenABatchCommitsAndTheNextFails_HearsOnlyTheCommittedBatchInOrder()
    {
        using var app = new TestApp(); var store = StoreOf(app);
        var heard = new List<string>();
        using var sub = store.Subscribe(b => { lock (heard) heard.AddRange(b.Select(e => e.Type)); });

        store.Append(new[] { new NewEvent("s", "A", new { }), new NewEvent("s", "B", new { }) });
        Record.Exception(() => store.Append(ABatchWithARejectedEvent()));

        Assert.Equal(new[] { "A", "B" }, heard);
    }
}
