using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Conversation;

/// <summary>A private channel is only for its members: someone who isn't in it can't read it, post in it, subscribe to it or hear what's said
/// in it, until they are added.</summary>
public class PrivateChannelTests
{
    sealed record World(TestApp App, Person Alex, Person Rosa, long Leads, long General) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    /// <summary>Lumen Labs with Alex (admin), Rosa and #general; Alex made #leads, a private channel Rosa isn't in.</summary>
    static async Task<World> APrivateChannelRosaIsNotIn()
    {
        var app = new TestApp();
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        var leads = await alex.Channel("leads", priv: true);
        return new World(app, alex, rosa, leads, app.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='general'"));
    }

    /// <summary>A browser of <paramref name="who"/>'s, connected, that records the bodies of the posts it hears, in order.</summary>
    static async Task<(HubConnection Hub, System.Threading.Channels.Channel<string> Heard)> ABrowser(World w, Person who)
    {
        var heard = System.Threading.Channels.Channel.CreateUnbounded<string>();
        var hub = who.Hub();
        hub.On<JsonElement>("post-created", p => heard.Writer.TryWrite(p.GetProperty("body").GetString()!));
        await hub.StartAsync();
        await hub.InvokeAsync("Subscribe", w.General);          // a round trip: the server has put the browser in its channels' groups
        return (hub, heard);
    }

    static async Task<string> Next(System.Threading.Channels.Channel<string> heard)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await heard.Reader.ReadAsync(cts.Token);
    }

    [Fact]
    public async Task ReadPosts_InAPrivateChannelSheIsNotIn_IsNotFound()
    {
        using var w = await APrivateChannelRosaIsNotIn();

        var r = await w.Rosa.Http.GetAsync($"/api/channels/{w.Leads}/posts");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Post_InAPrivateChannelSheIsNotIn_IsNotFound()
    {
        using var w = await APrivateChannelRosaIsNotIn();

        var r = await w.Rosa.Http.PostAsJsonAsync($"/api/channels/{w.Leads}/posts", new { body = "hi" });

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Subscribe_ToAPrivateChannelSheIsNotIn_IsRefused()
    {
        using var w = await APrivateChannelRosaIsNotIn();
        var (hub, _) = await ABrowser(w, w.Rosa);
        await using var _hub = hub;

        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("Subscribe", w.Leads));
    }

    /// <summary>Posts reach a browser in the order they're made, so hearing a later post in #general means the private one was never sent.</summary>
    [Fact]
    public async Task PostCreated_InAPrivateChannelSheIsNotIn_DoesNotReachHer()
    {
        using var w = await APrivateChannelRosaIsNotIn();
        var (hub, heard) = await ABrowser(w, w.Rosa);
        await using var _hub = hub;

        await w.Alex.Post(w.Leads, "secret");
        await w.Alex.Post(w.General, "Standup in five minutes.");

        Assert.Equal("Standup in five minutes.", await Next(heard));
    }

    [Fact]
    public async Task PostCreated_InAPrivateChannelAfterSheIsAdded_ReachesHer()
    {
        using var w = await APrivateChannelRosaIsNotIn();
        var (hub, heard) = await ABrowser(w, w.Rosa);
        await using var _hub = hub;
        (await w.Alex.Http.PutAsync($"/api/channels/{w.Leads}/members/{w.Rosa.Id}", null)).EnsureSuccessStatusCode();

        await w.Alex.Post(w.Leads, "now you can see this");

        Assert.Equal("now you can see this", await Next(heard));
    }
}
