using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>A canvas service enrols like a pool: installing its package gives the admin a one-time code (CanvasServiceCodeIssued), the service
/// trades it for a token kept only as a hash (CanvasServiceEnrolled), and the token opens only the canvas hub, for its own package.</summary>
public class CanvasServiceEnrolmentTests
{
    static async Task<(TestApp App, Person Alex)> AServer(IReadOnlyDictionary<string, string>? settings = null)
    {
        var app = new TestApp(settings: settings);
        return (app, await app.Setup());
    }

    static IReadOnlyList<string> Stream(TestApp app) =>
        app.Sql().Query<string>("SELECT type FROM events WHERE stream_id='canvas-service-tracker' ORDER BY version").ToList();

    [Fact]
    public async Task Install_APackageWithAService_GivesItsServiceAOneTimeCode()
    {
        var (app, alex) = await AServer();
        using var _ = app;

        var res = await CanvasPackageZip.Install(alex, TrackerPackage.Zip());

        var service = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("service");
        Assert.Equal(("tracker-service", 10), (service.GetProperty("name").GetString(), service.GetProperty("expiresInMinutes").GetInt32()));
        Assert.Matches("^[A-Z0-9]{4}-[A-Z0-9]{4}$", service.GetProperty("code").GetString());
        Assert.Equal(["CanvasServiceCodeIssued"], Stream(app));
    }

    [Fact]
    public async Task Enrol_WithTheCode_RecordsCanvasServiceEnrolled_AndKeepsOnlyTheTokensHash()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await TrackerPackage.Install(alex);

        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);

        Assert.Equal(["CanvasServiceCodeIssued", "CanvasServiceEnrolled"], Stream(app));
        Assert.Equal(Tokens.Hash(service.Token), app.Sql().ExecuteScalar<string>("SELECT token_hash FROM canvas_service_secrets WHERE package_id='tracker'"));
    }

    [Fact]
    public async Task Enrol_WithACodeUsedAlready_IsRefused()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        var code = await TrackerPackage.Install(alex);
        await using var first = await FakeTrackerService.Enrol(app, code, connect: false);

        var again = await app.CreateClient().PostAsJsonAsync(CanvasProtocol.EnrolRoute, new CanvasServiceEnrolRequest(code, "elsewhere"));

        Assert.Equal((HttpStatusCode.BadRequest, "That code isn't valid. It may have been used already."),
            (again.StatusCode, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()));
    }

    [Fact]
    public async Task NewCode_ForAServicePackage_LetsItsServiceEnrolAgain()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await TrackerPackage.Install(alex);

        var res = await alex.Http.PostAsJsonAsync("/api/canvas-packages/tracker/code", new { });
        var code = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;

        await using var service = await FakeTrackerService.Enrol(app, code, connect: false);
        Assert.Equal("CanvasServiceEnrolled", Stream(app)[^1]);
    }

    [Fact]
    public async Task Install_APackageWithAService_OnAServerWithoutCanvasServices_IsRefused()
    {
        var (app, alex) = await AServer(new Dictionary<string, string> { ["COWORK_CANVAS_SERVICES"] = "off" });
        using var _ = app;

        var res = await CanvasPackageZip.Install(alex, TrackerPackage.Zip());

        Assert.Equal((HttpStatusCode.BadRequest, 0), (res.StatusCode, Stream(app).Count));
    }

    [Fact]
    public async Task TheServicesToken_DoesntOpenThePoolHub()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, await TrackerPackage.Install(alex), connect: false);

        var pool = FakePool.HubFor(app, "/hubs/pool", service.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => pool.StartAsync());
    }

    [Fact]
    public async Task AfterItsPackageIsRemoved_TheServicesTokenNoLongerConnects()
    {
        var (app, alex) = await AServer();
        using var _ = app;
        await using var service = await FakeTrackerService.Enrol(app, await TrackerPackage.Install(alex), connect: false);
        (await CanvasPackageZip.Remove(alex, TrackerPackage.Id)).EnsureSuccessStatusCode();

        var hub = FakePool.HubFor(app, CanvasProtocol.Hub, service.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => hub.StartAsync());
    }
}
