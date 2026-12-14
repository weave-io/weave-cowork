using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>Everyone signed in can see which version of CoWork the server runs (decided 14 December 2026, ideas/version-and-updates): the
/// web app shows it at the bottom of the server menu. Nobody who hasn't signed in can.</summary>
public class ServerVersionTests
{
    static readonly BuildVersion Built = new("4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e", new DateTimeOffset(2026, 12, 14, 18, 41, 5, TimeSpan.Zero));

    static TestApp AServerBuiltAs(BuildVersion v) => new(services: s => s.AddSingleton(v));

    [Fact]
    public async Task Bootstrap_ForSomeoneWhoIsNoAdmin_SaysWhichVersionTheServerIs()
    {
        using var app = AServerBuiltAs(Built);
        var alex = await app.Setup();
        var rosa = await app.Join(alex, "rosa", "Rosa");

        var version = (await rosa.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("server").GetProperty("version");

        Assert.Equal(("4f2c9e1a7b3d5c8e9f0a1b2c3d4e5f6a7b8c9d0e", "4f2c9e1", 1797273665000L),
            (version.GetProperty("commit").GetString(), version.GetProperty("shortCommit").GetString(), version.GetProperty("date").GetInt64()));
    }

    [Fact]
    public async Task Version_ForAServerThatKnowsNoVersion_SaysSoWithNulls()
    {
        using var app = AServerBuiltAs(new BuildVersion(null, null));
        var alex = await app.Setup();

        var version = await alex.Http.GetFromJsonAsync<JsonElement>("/api/version");

        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (version.GetProperty("commit").ValueKind, version.GetProperty("date").ValueKind));
    }

    [Fact]
    public async Task Version_BeforeSigningIn_IsRefused()
    {
        using var app = AServerBuiltAs(Built);
        await app.Setup();

        var r = await app.CreateClient().GetAsync("/api/version");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
