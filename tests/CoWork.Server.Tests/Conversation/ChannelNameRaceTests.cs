using System.Net;
using System.Net.Http.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>Two people racing for the same channel name can't both win: one channel is made and the others are told it exists.</summary>
public class ChannelNameRaceTests
{
    [Fact]
    public async Task CreateChannel_SixAtOnceWithTheSameName_MakesOneAndRefusesTheRest()
    {
        using var app = new TestApp();
        var alex = await app.Setup();

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => alex.Http.PostAsJsonAsync("/api/channels", new { name = "same" })));

        Assert.Equal((1, 5), (results.Count(r => r.StatusCode == HttpStatusCode.OK), results.Count(r => r.StatusCode == HttpStatusCode.Conflict)));
    }
}
