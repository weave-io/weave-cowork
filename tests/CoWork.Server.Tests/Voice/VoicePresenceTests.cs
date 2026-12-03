using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Voice;

/// <summary>Who is in a voice channel's call is pushed live to everyone who can see the channel, and a dropped connection leaves the call.</summary>
public class VoicePresenceTests
{
    /// <summary>Lumen Labs with voice configured: Alex (admin) and Rosa, each with a browser connected; the voice channels #standup and
    /// #leads-call (private, Rosa isn't in it). Rosa's browser hears who is in #standup's call.</summary>
    sealed class World : IAsyncDisposable
    {
        readonly System.Threading.Channels.Channel<long[]> _inStandup = System.Threading.Channels.Channel.CreateUnbounded<long[]>();
        public TestApp App { get; private init; } = null!;
        public Person Alex { get; private init; } = null!;
        public Person Rosa { get; private init; } = null!;
        public long Standup { get; private init; }
        public long LeadsCall { get; private init; }
        public HubConnection AlexsBrowser { get; private init; } = null!;
        public HubConnection RosasBrowser { get; private init; } = null!;

        public static async Task<World> LumenLabsWithVoice()
        {
            var app = new TestApp(voice: true);
            var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
            var w = new World
            {
                App = app, Alex = alex, Rosa = rosa, Standup = await alex.VoiceChannel("standup"), LeadsCall = await alex.VoiceChannel("leads-call", priv: true),
                AlexsBrowser = alex.Hub(), RosasBrowser = rosa.Hub(),
            };
            w.RosasBrowser.On<JsonElement>("voice-presence", p =>
            {
                if (p.GetProperty("channelId").GetInt64() == w.Standup) w._inStandup.Writer.TryWrite(p.GetProperty("memberIds").EnumerateArray().Select(x => x.GetInt64()).ToArray());
            });
            await w.RosasBrowser.StartAsync();
            await w.AlexsBrowser.StartAsync();
            await w.RosasBrowser.InvokeAsync("Subscribe", w.Standup);          // a round trip: the server has put each browser in its channels' groups
            await w.AlexsBrowser.InvokeAsync("Subscribe", w.Standup);
            return w;
        }

        /// <summary>The next "who is in #standup's call" Rosa's browser hears.</summary>
        public async Task<long[]> NextInStandup()
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await _inStandup.Reader.ReadAsync(cts.Token);
        }

        public async ValueTask DisposeAsync()
        {
            await AlexsBrowser.DisposeAsync(); await RosasBrowser.DisposeAsync();
            App.Dispose();
        }
    }

    [Fact]
    public async Task JoinVoice_ByTheFirstPerson_TellsOthersTheyAreInTheCall()
    {
        await using var w = await World.LumenLabsWithVoice();

        await w.AlexsBrowser.InvokeAsync("JoinVoice", w.Standup);

        Assert.Equal(new[] { w.Alex.Id }, await w.NextInStandup());
    }

    [Fact]
    public async Task JoinVoice_BySomeoneElse_TellsEveryoneWhoIsInTheCall()
    {
        await using var w = await World.LumenLabsWithVoice();
        await w.AlexsBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();

        await w.RosasBrowser.InvokeAsync("JoinVoice", w.Standup);

        Assert.Equal(new[] { w.Alex.Id, w.Rosa.Id }, await w.NextInStandup());
    }

    [Fact]
    public async Task Bootstrap_DuringACall_SaysWhoIsInIt()
    {
        await using var w = await World.LumenLabsWithVoice();
        await w.AlexsBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();
        await w.RosasBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();

        var boot = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal(2, boot.GetProperty("voicePresence").GetProperty(w.Standup.ToString()).GetArrayLength());
    }

    [Fact]
    public async Task JoinVoice_InAPrivateVoiceChannelSheCannotSee_IsRefused()
    {
        await using var w = await World.LumenLabsWithVoice();

        await Assert.ThrowsAsync<HubException>(() => w.RosasBrowser.InvokeAsync("JoinVoice", w.LeadsCall));
    }

    /// <summary>Alex's tab closes.</summary>
    [Fact]
    public async Task DroppedConnection_LeavesTheCall()
    {
        await using var w = await World.LumenLabsWithVoice();
        await w.AlexsBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();
        await w.RosasBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();

        await w.AlexsBrowser.StopAsync();

        Assert.Equal(new[] { w.Rosa.Id }, await w.NextInStandup());
    }

    [Fact]
    public async Task LeaveVoice_ByTheLastPersonInTheCall_LeavesItEmpty()
    {
        await using var w = await World.LumenLabsWithVoice();
        await w.RosasBrowser.InvokeAsync("JoinVoice", w.Standup);
        await w.NextInStandup();

        await w.RosasBrowser.InvokeAsync("LeaveVoice");

        Assert.Empty(await w.NextInStandup());
    }
}
