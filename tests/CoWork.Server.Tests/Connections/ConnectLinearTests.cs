using System.Net;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// An admin adds the company's Linear once: sets the Linear kind (the MCP kind, configured for Linear) up with the company's OAuth application,
/// then installs it in the workspace, where it acts as itself, and the workspace is a connection. The application's secret and the refresh
/// token Linear hands back stay out of the events, encrypted.
/// </summary>
public class ConnectLinearTests
{
    [Fact]
    public async Task SetUpLinear_ByAnAdmin_KeepsTheClientSecretOutOfTheEvents()
    {
        await using var w = await LinearWorld.LumenLabs();

        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE data LIKE @s", new { s = $"%{FakeLinear.ClientSecretValue}%" }));
    }

    [Fact]
    public async Task SetUpLinear_BySomeoneWhoIsNotAnAdmin_IsRefused()
    {
        await using var w = await LinearWorld.LumenLabs();

        var r = await w.SetUpLinear(w.Rosa);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Authorize_ForLinear_SendsTheAdminToLinearsAuthorizePageForTheAppActingAsItself()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        var page = await w.Authorize();

        var q = System.Web.HttpUtility.ParseQueryString(page.Query);
        Assert.Equal(($"{w.Linear.Url}/oauth/authorize", FakeLinear.ClientIdValue, "app", "read,write", "code"),
            (page.GetLeftPart(UriPartial.Path), q["client_id"], q["actor"], q["scope"], q["response_type"]));
    }

    [Fact]
    public async Task Authorize_ForLinear_AsksLinearToSendTheAdminBackToTheConnectCallback()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        var page = await w.Authorize();

        Assert.EndsWith("/api/connections/callback", System.Web.HttpUtility.ParseQueryString(page.Query)["redirect_uri"]);
    }

    [Fact]
    public async Task BackFromLinear_AfterTheAppWasInstalled_AddsAConnectionToTheWorkspace()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        await w.BackFromLinear(await w.Authorize());

        var added = Assert.Single(w.App.Events("ConnectionAdded"));
        Assert.Equal(("linear", FakeLinear.Workspace, FakeLinear.WorkspaceId), (added.Str("kind"), added.Str("account"), added.Str("externalId")));
    }

    [Fact]
    public async Task BackFromLinear_AfterTheAppWasInstalled_KeepsTheRefreshTokenOutOfTheEvents()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        await w.BackFromLinear(await w.Authorize());

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE data LIKE '%lin_refresh_%' OR data LIKE '%lin_oauth_%'"));
    }

    [Fact]
    public async Task BackFromLinear_AfterTheAppWasInstalled_KeepsTheRefreshTokenEncrypted()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        await w.BackFromLinear(await w.Authorize());

        Assert.Equal((1L, false), w.App.Sql().QueryFirst<(long, bool)>("SELECT protected, value LIKE '%lin_refresh_%' FROM server_secrets WHERE key LIKE 'connection\\_%' ESCAPE '\\' AND key NOT LIKE 'connection\\_kind%' ESCAPE '\\'"));
    }

    [Fact]
    public async Task BackFromLinear_WithACodeLinearDidNotGive_SaysWhatLinearSaid()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await w.SetUpLinear()).EnsureSuccessStatusCode();

        var back = await w.BackFromLinear(await w.Authorize(), code: "a-forged-code");

        Assert.Equal("/?connection-error=" + Uri.EscapeDataString("Linear said 400: The code is not valid."), back);
    }

    [Fact]
    public async Task Dialog_WithLinearConnected_SaysTheAppActsAsCoWorkAndHowManyTeamsItReaches()
    {
        await using var w = await LinearWorld.LumenLabs();
        await w.LumenLabsOnLinear();

        var row = (await w.Dialog()).GetProperty("connections")[0];

        Assert.Equal(("CoWork's app in the Lumen Labs workspace · acts as CoWork", 3, "teams"),
            (row.GetProperty("summary").GetString(), row.GetProperty("reaches").GetInt32(), row.GetProperty("noun").GetString()));
    }

    [Fact]
    public async Task Dialog_ListsLinearUnderTools()
    {
        await using var w = await LinearWorld.LumenLabs();

        var kinds = (await w.Dialog()).GetProperty("kinds").EnumerateArray();

        Assert.Equal("tool", kinds.First(k => k.GetProperty("id").GetString() == "linear").GetProperty("group").GetString());
    }

    [Fact]
    public async Task Reach_AfterLinearReplacedTheRefreshToken_KeepsTheNewOne()
    {
        await using var w = await LinearWorld.LumenLabs();
        var connection = await w.LumenLabsOnLinear();

        await w.Dialog();

        Assert.Equal(w.Linear.Refresh, w.KeptRefreshToken(connection));
    }

    [Fact]
    public async Task Disconnect_ALinearConnection_ForgetsItsRefreshToken()
    {
        await using var w = await LinearWorld.LumenLabs();
        var connection = await w.LumenLabsOnLinear();

        (await w.Alex.Http.DeleteAsync($"/api/connections/{connection}")).EnsureSuccessStatusCode();

        Assert.Equal(0, w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM server_secrets WHERE key=@k", new { k = $"connection_{connection}" }));
    }
}
