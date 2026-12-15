using CoWork.Contracts;
using Dapper;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Connect canvas service: on every connection a service declares the canvas.json it serves, which must be its installed package's,
/// in a version of the canvas protocol the server speaks (CanvasServiceConnected). A dropped connection is CanvasServiceDisconnected, and gone
/// longer than the grace period the service is offline (Canvas service grace: CanvasServiceWentOffline).</summary>
public class ConnectCanvasServiceTests
{
    static async Task<(TestApp App, string Code)> ATrackerInstalled(CapturedLog? log = null)
    {
        var app = new TestApp(services: log is null ? null : log.Into);
        var alex = await app.Setup();
        return (app, await TrackerPackage.Install(alex));
    }

    static IReadOnlyList<string> Stream(TestApp app) =>
        app.Sql().Query<string>("SELECT type FROM events WHERE stream_id='canvas-service-tracker' ORDER BY version").ToList();

    [Fact]
    public async Task Declare_TheInstalledCanvasJson_RecordsCanvasServiceConnected()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;

        await using var service = await FakeTrackerService.Enrol(app, code);

        Assert.Equal("CanvasServiceConnected", Stream(app)[^1]);
        Assert.True(app.Services.GetRequiredService<CanvasServices>().IsOnline(TrackerPackage.Id));
    }

    [Fact]
    public async Task Declare_AnotherVersionOfThePackage_IsRefusedSayingWhichIsInstalled()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);

        var declared = await service.Connect(TrackerPackage.Manifest("0.2.0"));

        Assert.Equal((false, "tracker-service serves tracker 0.2.0, and tracker 0.1.0 is installed: run the service that matches the package, or install the package it serves."),
            (declared.Ok, declared.Problem));
        Assert.DoesNotContain("CanvasServiceConnected", Stream(app));
    }

    [Fact]
    public async Task Declare_ACanvasJsonThatIsntTheInstalledOne_IsRefused()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);

        var declared = await service.Connect(TrackerPackage.Manifest().Replace("\"asks\": true", "\"asks\": false"));

        Assert.Equal((false, "tracker-service's canvas.json for tracker 0.1.0 isn't the one an admin installed: run the service that matches the package."), (declared.Ok, declared.Problem));
    }

    [Fact]
    public async Task Declare_InAProtocolVersionTheServerDoesntSpeak_SaysWhichSideToUpdate()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);

        var declared = await service.Connect(protocol: CanvasProtocol.Version + 1);

        Assert.Equal((false, $"tracker-service speaks version {CanvasProtocol.Version + 1} of the canvas protocol, and this server speaks version {CanvasProtocol.Version}: update CoWork."),
            (declared.Ok, declared.Problem));
    }

    [Fact]
    public async Task AServiceThatDrops_IsOfflineOnceTheGracePeriodRunsOut()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;
        var service = await FakeTrackerService.Enrol(app, code);
        await service.Stop();
        var services = app.Services.GetRequiredService<CanvasServices>();

        services.CheckGone(Db.Now() + (long)CanvasServices.Grace.TotalMilliseconds + 1000);

        Assert.Equal(["CanvasServiceDisconnected", "CanvasServiceWentOffline"], Stream(app).TakeLast(2));
    }

    [Fact]
    public async Task AServiceThatDrops_IsNotOfflineWithinTheGracePeriod()
    {
        var (app, code) = await ATrackerInstalled();
        using var _ = app;
        var service = await FakeTrackerService.Enrol(app, code);
        await service.Stop();

        app.Services.GetRequiredService<CanvasServices>().CheckGone(Db.Now());

        Assert.DoesNotContain("CanvasServiceWentOffline", Stream(app));
    }

    [Fact]
    public void TheCanvasHub_WaitsTwiceASignalRClientsDefaultKeepAlive_BeforeDroppingAQuietService()
    {
        using var app = new TestApp();

        var hub = app.Services.GetRequiredService<IOptions<HubOptions<CanvasHub>>>().Value;

        // every SignalR client (JavaScript, .NET, Java) pings every 15 s unless its author changes it: a service that sets nothing stays connected
        Assert.True(hub.ClientTimeoutInterval >= TimeSpan.FromSeconds(30), $"the canvas hub drops a service it hasn't heard from in {hub.ClientTimeoutInterval}");
    }

    [Fact]
    public async Task AServiceWhoseNetworkGoesAway_IsLoggedAsAWarningNamingTheService()
    {
        var log = new CapturedLog();
        var (app, code) = await ATrackerInstalled(log);
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);
        Assert.True((await service.ConnectOverWebSockets()).Ok);

        service.LoseTheNetwork();
        await Wait.Until(() => !app.Services.GetRequiredService<CanvasServices>().IsOnline(TrackerPackage.Id), "the tracker's service to drop");

        Assert.Contains(log.At(LogLevel.Warning), m => m.StartsWith("The server dropped canvas service tracker-service's connection"));
    }

    [Fact]
    public async Task AServiceThatStops_IsNotLoggedAsAWarning()
    {
        var log = new CapturedLog();
        var (app, code) = await ATrackerInstalled(log);
        using var _ = app;
        var service = await FakeTrackerService.Enrol(app, code, connect: false);
        Assert.True((await service.ConnectOverWebSockets()).Ok);

        await service.Stop();

        Assert.DoesNotContain(log.At(LogLevel.Warning), m => m.StartsWith("The server dropped"));
    }
}
