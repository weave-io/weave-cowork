using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using static CoWork.Server.Tests.ConnectionPackageZip;

namespace CoWork.Server.Tests.Connections;

/// <summary>
/// An admin installs a connection package (ideas/connection-packages, slice 1): CoWork checks its connection.json, records
/// ConnectionPackageInstalled, and its kind is one more in Connect a service, connected like Linear's. Removing it is refused while it is
/// connected. Linear's package ships with CoWork and can't be installed over or removed.
/// </summary>
public class InstallConnectionPackageTests
{
    static async Task<IEnumerable<JsonElement>> Kinds(LinearWorld w) => (await w.Dialog()).GetProperty("kinds").EnumerateArray();

    /// <summary>Alex sets the tracker's kind up with the pretend service's OAuth application and connects the Lumen Labs account, as for Linear.</summary>
    static async Task ConnectTheTracker(LinearWorld w)
    {
        (await w.Alex.Http.PutAsJsonAsync("/api/connections/kinds/tracker", new { settings = new Dictionary<string, string> { ["clientId"] = FakeLinear.ClientIdValue }, secret = FakeLinear.ClientSecretValue })).EnsureSuccessStatusCode();
        var authorize = await w.Alex.Http.GetAsync("/api/connections/tracker/authorize");
        var state = System.Web.HttpUtility.ParseQueryString(authorize.Headers.Location!.Query)["state"];
        await w.Alex.Http.GetAsync($"/api/connections/callback?code={FakeLinear.Code}&state={Uri.EscapeDataString(state!)}");
    }

    [Fact]
    public async Task Install_ByAnAdmin_RecordsConnectionPackageInstalledInThePackagesStream()
    {
        await using var w = await LinearWorld.LumenLabs();

        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        var installed = Assert.Single(w.App.Events("ConnectionPackageInstalled"));
        Assert.Equal(("connection-package-tracker", "1.0.0"), (installed.StreamId, installed.Str("version")));
    }

    [Fact]
    public async Task Install_ByAnAdmin_PutsItsKindInConnectAService()
    {
        await using var w = await LinearWorld.LumenLabs();

        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        Assert.Contains(await Kinds(w), k => k.GetProperty("id").GetString() == "tracker" && k.GetProperty("group").GetString() == "tool");
    }

    [Fact]
    public async Task Install_BySomeoneWhoIsNotAnAdmin_IsRefused()
    {
        await using var w = await LinearWorld.LumenLabs();

        var r = await Install(w.Rosa, Zip(ATrackerPackage(w.Linear.Url)));

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Check_APackageWithProblems_ListsEachOne()
    {
        await using var w = await LinearWorld.LumenLabs();
        var manifest = ATrackerPackage(w.Linear.Url);
        manifest.Remove("account"); manifest["version"] = "one";

        var r = await Check(w.Alex, Zip(manifest));

        var body = await r.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((HttpStatusCode.BadRequest, 2), (r.StatusCode, body.GetProperty("problems").GetArrayLength()));
    }

    [Fact]
    public async Task Check_APackage_RecordsNothing()
    {
        await using var w = await LinearWorld.LumenLabs();

        (await Check(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        Assert.Empty(w.App.Events("ConnectionPackageInstalled"));
    }

    [Fact]
    public async Task Install_APackageWithThePackageIdOfOneThatShipsWithCoWork_IsRefused()
    {
        await using var w = await LinearWorld.LumenLabs();

        var r = await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url, id: "linear")));

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Install_APackageWithItsOwnConnectionService_IsRefusedForNow()
    {
        await using var w = await LinearWorld.LumenLabs();
        var manifest = ATrackerPackage(w.Linear.Url); manifest["service"] = true;

        var r = await Install(w.Alex, Zip(manifest));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task Connect_AnInstalledPackagesKind_AddsAConnectionToTheAccountItsAccountToolNames()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        await ConnectTheTracker(w);

        var added = Assert.Single(w.App.Events("ConnectionAdded"));
        Assert.Equal(("tracker", FakeLinear.Workspace), (added.Str("kind"), added.Str("account")));
    }

    [Fact]
    public async Task Remove_AnInstalledPackageNobodyConnected_TakesItsKindOutOfConnectAService()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        (await Remove(w.Alex, "tracker")).EnsureSuccessStatusCode();

        Assert.DoesNotContain(await Kinds(w), k => k.GetProperty("id").GetString() == "tracker");
    }

    [Fact]
    public async Task Remove_APackageThatIsConnected_IsRefused()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();
        await ConnectTheTracker(w);

        var r = await Remove(w.Alex, "tracker");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Remove_ThePackageThatShipsWithCoWork_IsRefused()
    {
        await using var w = await LinearWorld.LumenLabs();

        var r = await Remove(w.Alex, "linear");

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
    }

    [Fact]
    public async Task Packages_ForAnAdmin_ListLinearAsShippingWithCoWorkAndInstalledOnesWithWhoInstalledThem()
    {
        await using var w = await LinearWorld.LumenLabs();
        (await Install(w.Alex, Zip(ATrackerPackage(w.Linear.Url)))).EnsureSuccessStatusCode();

        var list = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/connection-packages");

        Assert.Equal([("linear", true, null), ("tracker", false, "Alex")], list.EnumerateArray()
            .Select(p => (p.GetProperty("package").GetProperty("id").GetString(), p.GetProperty("package").GetProperty("shipsWithCoWork").GetBoolean(), p.GetProperty("installedBy").GetString())).ToList());
    }
}
