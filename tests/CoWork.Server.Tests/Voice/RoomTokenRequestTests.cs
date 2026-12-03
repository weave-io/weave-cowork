using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoWork.Server.Tests.Voice;

/// <summary>Asking for a room token: only people who can see a voice channel get one, and a server without voice configured has voice
/// channels but gives no token.</summary>
public class RoomTokenRequestTests
{
    static byte[] Unb64(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
    static Task<HttpResponseMessage> AskForAToken(HttpClient http, long channel) => http.PostAsync($"/api/channels/{channel}/voice/token", null);

    sealed record World(TestApp App, Person Alex, Person Rosa, long Standup, long LeadsCall, long Text) : IDisposable
    {
        public void Dispose() => App.Dispose();
    }

    /// <summary>Lumen Labs with voice configured: Alex (admin) and Rosa; the voice channels #standup and #leads-call (private, Rosa isn't in it),
    /// and the text channel #general2.</summary>
    static async Task<World> LumenLabsWithVoice()
    {
        var app = new TestApp(voice: true);
        var alex = await app.Setup(); var rosa = await app.Join(alex, "rosa", "Rosa");
        return new World(app, alex, rosa, await alex.VoiceChannel("standup"), await alex.VoiceChannel("leads-call", priv: true), await alex.Channel("general2"));
    }

    /// <summary>Lumen Labs without voice configured, with Alex and the voice channel #standup.</summary>
    static async Task<(TestApp App, Person Alex, long Standup)> LumenLabsWithoutVoice()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        return (app, alex, await alex.VoiceChannel("standup"));
    }

    [Fact]
    public async Task Bootstrap_WithoutVoiceConfigured_SaysVoiceIsOff()
    {
        var (app, alex, _) = await LumenLabsWithoutVoice();
        using var _app = app;

        var boot = await alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.False(boot.GetProperty("voice").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task MakeVoiceChannel_WithoutVoiceConfigured_MakesAVoiceChannel()
    {
        var (app, alex, standup) = await LumenLabsWithoutVoice();
        using var _app = app;

        var boot = await alex.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal("voice", boot.GetProperty("channels").EnumerateArray().First(c => c.GetProperty("id").GetInt64() == standup).GetProperty("kind").GetString());
    }

    [Fact]
    public async Task RoomToken_WithoutVoiceConfigured_IsUnavailable()
    {
        var (app, alex, standup) = await LumenLabsWithoutVoice();
        using var _app = app;

        var r = await AskForAToken(alex.Http, standup);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
    }

    [Fact]
    public async Task JoinVoice_WithoutVoiceConfigured_IsRefused()
    {
        var (app, alex, standup) = await LumenLabsWithoutVoice();
        using var _app = app;
        await using var hub = alex.Hub(); await hub.StartAsync();

        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync("JoinVoice", standup));
    }

    [Fact]
    public async Task Bootstrap_WithVoiceConfigured_SaysWhereTheVoiceServerIs()
    {
        using var w = await LumenLabsWithVoice();

        var boot = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap");

        Assert.Equal("ws://livekit.test:7880", boot.GetProperty("voice").GetProperty("url").GetString());
    }

    [Fact]
    public async Task RoomToken_ForAVoiceChannelSheCanSee_IsForHerInThatChannelsRoom()
    {
        using var w = await LumenLabsWithVoice();

        var r = await AskForAToken(w.Rosa.Http, w.Standup);

        r.EnsureSuccessStatusCode();
        var token = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        var claims = JsonDocument.Parse(Unb64(token.Split('.')[1])).RootElement;
        Assert.Equal((w.Rosa.Id.ToString(), "Rosa", $"channel-{w.Standup}"),
            (claims.GetProperty("sub").GetString(), claims.GetProperty("name").GetString(), claims.GetProperty("video").GetProperty("room").GetString()));
    }

    [Fact]
    public async Task RoomToken_ForAPrivateVoiceChannelSheIsNotIn_IsNotFound()
    {
        using var w = await LumenLabsWithVoice();

        var r = await AskForAToken(w.Rosa.Http, w.LeadsCall);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task RoomToken_ForAPrivateVoiceChannelHeIsIn_IsGiven()
    {
        using var w = await LumenLabsWithVoice();

        var r = await AskForAToken(w.Alex.Http, w.LeadsCall);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    [Fact]
    public async Task RoomToken_ForATextChannel_IsRefused()
    {
        using var w = await LumenLabsWithVoice();

        var r = await AskForAToken(w.Rosa.Http, w.Text);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task RoomToken_WithoutASignIn_IsRefused()
    {
        using var w = await LumenLabsWithVoice();

        var r = await AskForAToken(w.App.CreateClient(), w.Standup);

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
