namespace CoWork.Server.Tests.Conversation;

/// <summary>Deleting a channel is a recorded fact, in the channel's own stream, by whoever deleted it.</summary>
public class DeletedChannelTests
{
    [Fact]
    public async Task DeleteChannel_IsRecordedInTheChannelsStreamAsTheCallers()
    {
        using var app = new TestApp();
        var alex = await app.Setup();
        var old = await alex.Channel("old");

        (await alex.Http.DeleteAsync($"/api/channels/{old}")).EnsureSuccessStatusCode();

        var deleted = app.Events("ChannelDeleted").Single();
        Assert.Equal(($"channel-{old}", (long?)alex.Id), (deleted.StreamId, deleted.ActorId));
    }
}
