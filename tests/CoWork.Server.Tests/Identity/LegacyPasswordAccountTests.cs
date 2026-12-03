using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Identity;

/// <summary>A server from before single sign-on (people with passwords) opens set up, says its password accounts can't sign in, and links
/// nobody to the sign-in provider by itself.</summary>
public class LegacyPasswordAccountTests
{
    /// <summary>A server started on a copy of a database from before single sign-on (Fixtures/legacy-main-round1.db).</summary>
    sealed class ServerFromBeforeSingleSignOn : IDisposable
    {
        readonly string _path = Path.Combine(Path.GetTempPath(), $"cowork-legacy-{Guid.NewGuid():N}.db");
        public TestApp App { get; }

        public ServerFromBeforeSingleSignOn()
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "legacy-main-round1.db"), _path);
            App = new TestApp(existingDb: _path);
        }

        public void Dispose()
        {
            App.Dispose();
            foreach (var f in new[] { _path, _path + "-wal", _path + "-shm" }) try { File.Delete(f); } catch { }
        }
    }

    [Fact]
    public async Task SetupStatus_OnAServerFromBeforeSingleSignOn_SaysNoSetupIsNeeded()
    {
        using var server = new ServerFromBeforeSingleSignOn();

        var status = await server.App.CreateClient().GetFromJsonAsync<JsonElement>("/api/setup/status");

        Assert.False(status.GetProperty("needsSetup").GetBoolean());
    }

    [Fact]
    public async Task SetupStatus_OnAServerFromBeforeSingleSignOn_SaysItHasPasswordAccounts()
    {
        using var server = new ServerFromBeforeSingleSignOn();

        var status = await server.App.CreateClient().GetFromJsonAsync<JsonElement>("/api/setup/status");

        Assert.True(status.GetProperty("passwordAccounts").GetBoolean());
    }

    /// <summary>Nobody's password account is linked to the sign-in provider by itself.</summary>
    [Fact]
    public async Task SingleSignOn_ForSomeoneWithAPasswordAccount_DoesNotSignThemIn()
    {
        using var server = new ServerFromBeforeSingleSignOn();
        var rosa = new Person(server.App, "rosa");

        await server.App.Sso(rosa, FakeIssuer.For("rosa"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await rosa.Http.GetAsync("/api/bootstrap")).StatusCode);
    }
}
