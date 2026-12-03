using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CoWork.Server.Tests.Voice;

/// <summary>A room token: what lets a person into a voice channel's room on the voice server, an HS256 JWT with the video grant.</summary>
public class RoomTokenTests
{
    const string Secret = "a-secret-that-is-long-enough-for-livekit";
    const long Now = 1_800_000_000;

    /// <summary>A token for Alex (member 42) in the room "channel-7", for an hour from <see cref="Now"/>.</summary>
    static string AlexsTokenForChannel7() =>
        LiveKitToken.Create("apikey", Secret, "channel-7", "42", "Alex", TimeSpan.FromHours(1), DateTimeOffset.FromUnixTimeSeconds(Now));

    static byte[] Unb64(string s) => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/').PadRight((s.Length + 3) / 4 * 4, '='));
    static JsonElement Claims(string jwt) => JsonDocument.Parse(Unb64(jwt.Split('.')[1])).RootElement;

    [Fact]
    public void Create_IsThreeUnpaddedBase64UrlParts()
    {
        var jwt = AlexsTokenForChannel7();

        Assert.Equal(3, jwt.Split('.').Length);
        Assert.DoesNotContain(jwt, c => c is '=' or '+' or '/');
    }

    [Fact]
    public void Create_SaysItIsAnHS256Jwt()
    {
        var jwt = AlexsTokenForChannel7();

        Assert.Equal("""{"alg":"HS256","typ":"JWT"}""", Encoding.UTF8.GetString(Unb64(jwt.Split('.')[0])));
    }

    [Fact]
    public void Create_IsSignedWithTheSecret()
    {
        var parts = AlexsTokenForChannel7().Split('.');

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
        Assert.Equal(expected, Unb64(parts[2]));
    }

    [Fact]
    public void Create_SaysTheApiKeyTheMemberAndTheirName()
    {
        var claims = Claims(AlexsTokenForChannel7());

        Assert.Equal(("apikey", "42", "Alex"), (claims.GetProperty("iss").GetString(), claims.GetProperty("sub").GetString(), claims.GetProperty("name").GetString()));
    }

    [Fact]
    public void Create_ExpiresWhenItsTimeIsUp()
    {
        var claims = Claims(AlexsTokenForChannel7());

        Assert.Equal(Now + 3600, claims.GetProperty("exp").GetInt64());
    }

    [Fact]
    public void Create_IsValidFromNowOrEarlier()
    {
        var claims = Claims(AlexsTokenForChannel7());

        Assert.True(claims.GetProperty("nbf").GetInt64() <= Now);
    }

    [Fact]
    public void Create_LetsThePersonJoinPublishAndSubscribeInTheRoom()
    {
        var video = Claims(AlexsTokenForChannel7()).GetProperty("video");

        Assert.Equal("channel-7", video.GetProperty("room").GetString());
        Assert.True(video.GetProperty("roomJoin").GetBoolean() && video.GetProperty("canPublish").GetBoolean() && video.GetProperty("canSubscribe").GetBoolean());
    }
}
