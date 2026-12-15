using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// A connection service (connection packages, slice 2): a service package's own process, which keeps its own credential for the system it
/// reaches. Installing the package gives its service a one-time code; it trades the code for a token kept only as a hash, connects out to
/// /hubs/connections and declares the connection.json an admin installed. Connecting its kind asks it which account it acts as, and what the
/// connection reaches is what it says it reaches. Gone longer than the grace period, it's offline.
/// </summary>
public class ConnectionServiceTests
{
    static async Task<(TestApp App, Person Alex)> AServer()
    {
        var app = new TestApp();
        return (app, await app.Setup());
    }

    static IReadOnlyList<string> Stream(TestApp app) =>
        app.Sql().Query<string>("SELECT type FROM events WHERE stream_id='connection-service-ledger' ORDER BY version").ToList();

    /// <summary>Alex presses Connect for Ledger: there's nothing to sign in to, so the browser comes straight back to the connect callback.
    /// Returns where CoWork then sends the browser.</summary>
    static async Task<string> ConnectLedger(Person alex)
    {
        var authorize = await alex.Http.GetAsync("/api/connections/ledger/authorize");
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        var back = await alex.Http.GetAsync(authorize.Headers.Location!.PathAndQuery);
        return back.Headers.Location!.OriginalString;
    }

    [Fact]
    public async Task Install_APackageWithItsOwnService_GivesItsServiceAOneTimeCode()
    {
        var (app, alex) = await AServer();
        using var _ = app;

        var res = await ConnectionPackageZip.Install(alex, ConnectionPackageZip.Zip(LedgerPackage.Manifest()));

        var service = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("service");
        Assert.Equal(("ledger-service", "ConnectionServiceCodeIssued"), (service.GetProperty("name").GetString(), Assert.Single(Stream(app))));
    }

    [Fact]
    public async Task Enrol_WithTheCode_KeepsOnlyTheTokensHash()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await LedgerPackage.Install(alex);

        await using var service = await FakeLedgerService.Enrol(app, code, connect: false);

        Assert.Equal(Tokens.Hash(service.Token), app.Sql().ExecuteScalar<string>("SELECT token_hash FROM connection_service_secrets WHERE package_id='ledger'"));
    }

    [Fact]
    public async Task Enrol_WithACodeUsedAlready_IsRefused()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await LedgerPackage.Install(alex);
        await using var first = await FakeLedgerService.Enrol(app, code, connect: false);

        var again = await app.CreateClient().PostAsJsonAsync(ConnectionProtocol.EnrolRoute, new ConnectionServiceEnrolRequest(code, "elsewhere"));

        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
    }

    [Fact]
    public async Task Connect_DeclaringTheInstalledPackage_RecordsConnectionServiceConnected()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await LedgerPackage.Install(alex);

        await using var service = await FakeLedgerService.Enrol(app, code);

        Assert.Equal(["ConnectionServiceCodeIssued", "ConnectionServiceEnrolled", "ConnectionServiceConnected"], Stream(app));
    }

    [Fact]
    public async Task Connect_DeclaringAnotherVersionOfThePackage_IsRefusedSayingWhichIsInstalled()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await LedgerPackage.Install(alex);
        await using var service = await FakeLedgerService.Enrol(app, code, connect: false);

        var declared = await service.Connect(LedgerPackage.Manifest("1.3.0"));

        Assert.Equal((false, "ledger-service serves ledger 1.3.0, and ledger 1.2.0 is installed: run the service that matches the package, or install the package it serves."),
            (declared.Ok, declared.Problem));
    }

    [Fact]
    public async Task Connect_SpeakingAnotherVersionOfTheProtocol_IsRefused()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await LedgerPackage.Install(alex);
        await using var service = await FakeLedgerService.Enrol(app, code, connect: false);

        var declared = await service.Connect(protocol: 2);

        Assert.False(declared.Ok);
    }

    [Fact]
    public async Task ConnectTheKind_WithItsServiceOnline_AddsAConnectionToTheAccountTheServiceActsAs()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await using var service = await FakeLedgerService.Enrol(app, await LedgerPackage.Install(alex));

        Assert.Equal("/?connected=Ledger", await ConnectLedger(alex));

        var added = Assert.Single(app.Events("ConnectionAdded"));
        Assert.Equal(("ledger", "Lumen Labs' Ledger, as svc-cowork", "svc-cowork"), (added.Str("kind"), added.Str("account"), added.Str("externalId")));
    }

    [Fact]
    public async Task Dialog_WithLedgerConnected_SaysWhatItsServiceReaches()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await using var service = await FakeLedgerService.Enrol(app, await LedgerPackage.Install(alex));
        await ConnectLedger(alex);

        var row = (await alex.Http.GetFromJsonAsync<JsonElement>("/api/connections")).GetProperty("connections")[0];

        Assert.Equal(("Through ledger-service · Lumen Labs' Ledger, as svc-cowork", 2, "books"),
            (row.GetProperty("summary").GetString(), row.GetProperty("reaches").GetInt32(), row.GetProperty("noun").GetString()));
    }

    [Fact]
    public async Task ConnectTheKind_BeforeItsServiceConnected_SaysItHasntConnectedYet()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await LedgerPackage.Install(alex);

        var back = await ConnectLedger(alex);

        Assert.Equal("/?connection-error=" + Uri.EscapeDataString("ledger-service hasn't connected yet: an admin starts it with its one-time code."), back);
    }

    [Fact]
    public async Task CheckGone_AServiceGoneLongerThanTheGracePeriod_IsOffline()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var service = await FakeLedgerService.Enrol(app, await LedgerPackage.Install(alex));
        await service.DisposeAsync();
        await Wait.Until(() => Stream(app).Contains("ConnectionServiceDisconnected"), "ledger-service to drop");

        app.Services.GetRequiredService<ConnectionServices>().CheckGone(Db.Now() + 60_000);

        Assert.Equal("offline", (await alex.Http.GetFromJsonAsync<JsonElement>("/api/connection-packages")).EnumerateArray()
            .Single(p => p.GetProperty("package").GetProperty("id").GetString() == "ledger").GetProperty("service").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Remove_TheServicesPackage_StopsItsTokenOpeningTheHub()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await using var service = await FakeLedgerService.Enrol(app, await LedgerPackage.Install(alex), connect: false);

        (await ConnectionPackageZip.Remove(alex, "ledger")).EnsureSuccessStatusCode();

        var refused = await Assert.ThrowsAsync<HttpRequestException>(() => service.Connect());
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
