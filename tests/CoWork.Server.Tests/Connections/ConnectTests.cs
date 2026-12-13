using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// An admin adds the company's GitHub once: sets the GitHub kind up with CoWork's app (its id, name and private key), then installs the app on
/// the organisation, and the installation is a connection, connected as the company. The private key stays out of the events.
/// </summary>
public class ConnectTests
{
    [Fact]
    public async Task SetUpGitHub_ByAnAdmin_KeepsThePrivateKeyOutOfTheEvents()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE data LIKE '%PRIVATE KEY%'"));
    }

    [Fact]
    public async Task SetUpGitHub_ByAnAdmin_KeepsThePrivateKeyEncrypted()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        Assert.Equal((1L, false), w.App.Sql().QueryFirst<(long, bool)>("SELECT protected, value LIKE '%PRIVATE KEY%' FROM server_secrets WHERE key='connection_kind_github'"));
    }

    [Fact]
    public async Task SetUpGitHub_BySomeoneWhoIsNotAnAdmin_IsRefused()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        var r = await w.SetUpGitHub(w.Rosa);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task SetUpGitHub_WithSomethingThatIsNotAPrivateKey_SaysWhatToPaste()
    {
        await using var w = await ConnectionsWorld.LumenLabs();

        var r = await w.SetUpGitHub(privateKey: "my-password");

        Assert.Equal("That isn't a private key: paste the whole .pem file, from -----BEGIN to -----END.", (await r.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Authorize_ForGitHub_SendsTheAdminToTheAppsInstallPage()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        var page = await w.Authorize();

        Assert.StartsWith($"{w.GitHub.Url}/apps/cowork-lumen/installations/new?state=", page.ToString());
    }

    [Fact]
    public async Task BackFromGitHub_AfterTheAppWasInstalled_AddsAConnectionToTheOrganisation()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        await w.BackFromGitHub(await w.Authorize());

        var added = Assert.Single(w.App.Events("ConnectionAdded"));
        Assert.Equal(("github", "lumen-labs", "77"), (added.Str("kind"), added.Str("account"), added.Str("externalId")));
    }

    [Fact]
    public async Task BackFromGitHub_AfterTheAppWasInstalled_IsRecordedAsTheAdmin()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        await w.BackFromGitHub(await w.Authorize());

        Assert.Equal(w.Alex.Id, Assert.Single(w.App.Events("ConnectionAdded")).ActorId);
    }

    [Fact]
    public async Task BackFromGitHub_AfterTheAppWasInstalled_ReturnsTheAdminToTheDialogSayingItIsConnected()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        var back = await w.BackFromGitHub(await w.Authorize());

        Assert.Equal("/?connected=GitHub", back);
    }

    [Fact]
    public async Task BackFromGitHub_SignedByAnotherKey_AddsNoConnection()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        using var other = RSA.Create(2048);
        (await w.SetUpGitHub(privateKey: other.ExportRSAPrivateKeyPem())).EnsureSuccessStatusCode();

        var back = await w.BackFromGitHub(await w.Authorize());

        Assert.Equal((0, "/?connection-error=GitHub%20said%20401%3A%20Bad%20credentials."), (w.App.Events("ConnectionAdded").Count, back));
    }

    [Fact]
    public async Task BackFromGitHub_WithAStateThisServerDidNotMake_AddsNoConnection()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        (await w.SetUpGitHub()).EnsureSuccessStatusCode();

        await w.BackFromGitHub(await w.Authorize(), state: "made-up");

        Assert.Empty(w.App.Events("ConnectionAdded"));
    }

    [Fact]
    public async Task BackFromGitHub_ForAnInstallationAlreadyConnected_AddsNoSecondConnection()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        await w.LumenLabsOnGitHub();

        await w.BackFromGitHub(await w.Authorize());

        Assert.Single(w.App.Events("ConnectionAdded"));
    }

    [Fact]
    public async Task Disconnect_ByAnAdmin_RemovesTheConnection()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        var id = await w.LumenLabsOnGitHub();

        (await w.Alex.Http.DeleteAsync($"/api/connections/{id}")).EnsureSuccessStatusCode();

        Assert.Equal(0, (await w.Dialog()).GetProperty("connections").GetArrayLength());
    }

    [Fact]
    public async Task Disconnect_BySomeoneWhoIsNotAnAdmin_IsRefused()
    {
        await using var w = await ConnectionsWorld.LumenLabs();
        var id = await w.LumenLabsOnGitHub();

        var r = await w.Rosa.Http.DeleteAsync($"/api/connections/{id}");

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
