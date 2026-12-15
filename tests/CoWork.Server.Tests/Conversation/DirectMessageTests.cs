using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Conversation;

/// <summary>
/// Direct and group messages (everyday conversation, slice 6): a conversation between people that only they see, admins included; starting
/// one with the same people opens the one they have; its people are fixed.
/// </summary>
public class DirectMessageTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, Person Sam) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    /// <summary>Alex (admin), Rosa and Sam.</summary>
    static async Task<World> AlexRosaAndSam()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        return new World(app, alex, await app.Join(alex, "rosa", "Rosa"), await app.Join(alex, "sam", "Sam"));
    }

    static async Task<long> Start(Person who, params Person[] with) =>
        (await (await who.Http.PostAsJsonAsync("/api/direct", new { memberIds = with.Select(p => p.Id) })).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();

    static async Task<bool> Sees(Person who, long channel) =>
        (await who.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("channels").EnumerateArray().Any(c => c.GetProperty("id").GetInt64() == channel);

    [Fact]
    public async Task Start_WithSam_IsAConversationSamSees()
    {
        using var w = await AlexRosaAndSam();

        var dm = await Start(w.Rosa, w.Sam);

        Assert.True(await Sees(w.Sam, dm));
    }

    [Fact]
    public async Task Start_WithSam_IsntSeenByAnyoneElseNotEvenAnAdmin()
    {
        using var w = await AlexRosaAndSam();

        var dm = await Start(w.Rosa, w.Sam);

        Assert.False(await Sees(w.Alex, dm));
    }

    [Fact]
    public async Task Start_IsADirectConversationWithNoProject()
    {
        using var w = await AlexRosaAndSam();

        var dm = await Start(w.Rosa, w.Sam);

        var channel = (await w.Sam.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("channels").EnumerateArray().Single(c => c.GetProperty("id").GetInt64() == dm);
        Assert.Equal(("direct", JsonValueKind.Null), (channel.GetProperty("kind").GetString(), channel.GetProperty("projectId").ValueKind));
    }

    [Fact]
    public async Task Start_AgainWithTheSamePeople_OpensTheOneTheyHave()
    {
        using var w = await AlexRosaAndSam();
        var first = await Start(w.Rosa, w.Sam);

        var again = await Start(w.Sam, w.Rosa);

        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Start_WithMorePeople_IsAnotherConversation()
    {
        using var w = await AlexRosaAndSam();
        var two = await Start(w.Rosa, w.Sam);

        var three = await Start(w.Rosa, w.Sam, w.Alex);

        Assert.NotEqual(two, three);
    }

    [Fact]
    public async Task Start_WithNobody_IsABadRequest()
    {
        using var w = await AlexRosaAndSam();

        var r = await w.Rosa.Http.PostAsJsonAsync("/api/direct", new { memberIds = new[] { w.Rosa.Id } });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Posts_InADirectMessage_AreNotFoundBySomeoneOutsideIt()
    {
        using var w = await AlexRosaAndSam();
        var dm = await Start(w.Rosa, w.Sam);
        await w.Rosa.Post(dm, "Coffee before the release call?");

        var r = await w.Alex.Http.GetAsync($"/api/channels/{dm}/posts");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task AddingSomeone_ToADirectMessage_IsRefused()
    {
        using var w = await AlexRosaAndSam();
        var dm = await Start(w.Rosa, w.Sam);

        var r = await w.Rosa.Http.PutAsync($"/api/channels/{dm}/members/{w.Alex.Id}", null);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Renaming_ADirectMessage_IsForbidden()
    {
        using var w = await AlexRosaAndSam();
        var dm = await Start(w.Rosa, w.Sam);

        var r = await w.Rosa.Http.PatchAsJsonAsync($"/api/channels/{dm}", new { name = "coffee" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Search_ByAnAdminOutsideIt_DoesntFindItsMessages()
    {
        using var w = await AlexRosaAndSam();
        var dm = await Start(w.Rosa, w.Sam);
        await w.Rosa.Post(dm, "the surprise party is on friday");
        await w.App.SettleViews();

        var found = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/search?q=surprise");

        Assert.Equal(0, found.GetProperty("messages").GetProperty("items").GetArrayLength());
    }
}
