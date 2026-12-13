using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using static CoWork.Server.Tests.CanvasPackageZip;

namespace CoWork.Server.Tests.Artifacts;

/// <summary>Install canvas package and Remove canvas package: an admin uploads a package's .zip; CoWork checks its canvas.json, stores its
/// files content-addressed in the artifact store and records CanvasPackageInstalled in canvas-package-{id}. Anything refused records nothing.</summary>
public class InstallCanvasPackageTests
{
    static async Task<(TestApp App, Person Alex, Person Rosa)> AServerWithAnAdminAndRosa()
    {
        var app = new TestApp();
        var alex = await app.Setup();
        return (app, alex, await app.Join(alex, "rosa", "Rosa"));
    }

    static IReadOnlyList<(string Type, string Data)> Stream(TestApp app, string id) =>
        app.Sql().Query<(string, string)>("SELECT type, data FROM events WHERE stream_id=@s ORDER BY version", new { s = $"canvas-package-{id}" }).ToList();

    [Fact]
    public async Task Install_ByAnAdmin_RecordsCanvasPackageInstalledInThePackagesStream()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        Assert.Equal(["CanvasPackageInstalled"], Stream(app, "board").Select(e => e.Type));
    }

    [Fact]
    public async Task Install_ByAnAdmin_StoresEachFileByItsHashInTheArtifactStore()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        var index = app.Sql().ExecuteScalar<string>("SELECT sha256 FROM canvas_package_files WHERE package_id='board' AND path='index.html'")!;
        Assert.Equal(BoardFiles()["index.html"], File.ReadAllText(app.Services.GetRequiredService<ArtifactStore>().PathOf(index)));
    }

    [Fact]
    public async Task Install_BySomeoneWhoIsntAnAdmin_IsForbiddenAndRecordsNothing()
    {
        var (app, _, rosa) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var res = await Install(rosa, ABoard());

        Assert.Equal((HttpStatusCode.Forbidden, 0), (res.StatusCode, Stream(app, "board").Count));
    }

    [Fact]
    public async Task Install_APackageWhoseCanvasJsonHasProblems_IsRefusedWithEachProblem()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var res = await Install(alex, ABoardWhoseManifestIs("""{ "id": "board", "version": "1", "title": "Board", "description": "Cards", "input": { "type": "object" }, "state": { "schema": { "type": "object" }, "initial": {} }, "view": { "frame": "./index.html" }, "reads": ["channels"] }"""));

        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(["\"version\" is like 1.0.0", "\"reads\" can name artifacts, not channels"], body.GetProperty("problems").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task Install_APackageWhoseCanvasJsonHasProblems_RecordsNothing()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        await Install(alex, ABoardWhoseManifestIs("""{ "id": "board" }"""));

        Assert.Empty(Stream(app, "board"));
    }

    [Fact]
    public async Task Install_SomethingThatIsntAZip_IsRefused()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var res = await Install(alex, "not a zip"u8.ToArray());

        Assert.Equal("That isn't a .zip file.", (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Install_APackageZippedInItsFolder_TakesTheFolderAsItsRoot()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        (await Install(alex, ABoardInAFolder())).EnsureSuccessStatusCode();

        Assert.Equal(["canvas.json", "icon.svg", "index.html", "state.schema.json", "style.css"],
            app.Sql().Query<string>("SELECT path FROM canvas_package_files WHERE package_id='board' ORDER BY path"));
    }

    [Theory]
    [InlineData("plan")]
    [InlineData("changes")]
    [InlineData("artifact")]
    public async Task Install_APackageWithAnIdCoWorkHasItself_IsRefused(string id)
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var res = await Install(alex, ABoardCalled(id));

        Assert.Equal((HttpStatusCode.Conflict, 0), (res.StatusCode, Stream(app, id).Count));
    }

    [Fact]
    public async Task Install_APackageThatsInstalledAlready_IsRefused()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        var res = await Install(alex, ABoard("0.4.0"));

        Assert.Equal("Board 0.3.0 is installed already. Remove it first to install another version.",
            (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Check_AValidPackage_SaysWhatItDeclares()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var body = await (await Check(alex, ABoard())).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(("board", "0.3.0", "Lumen Labs", "artifacts"), (body.GetProperty("id").GetString(), body.GetProperty("version").GetString(),
            body.GetProperty("publisher").GetString(), body.GetProperty("reads")[0].GetString()));
    }

    [Fact]
    public async Task Check_AValidPackage_RecordsNothing()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        (await Check(alex, ABoard())).EnsureSuccessStatusCode();

        Assert.Empty(Stream(app, "board"));
    }

    [Fact]
    public async Task Remove_AnInstalledPackage_RecordsCanvasPackageRemoved()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        (await Remove(alex)).EnsureSuccessStatusCode();

        Assert.Equal(["CanvasPackageInstalled", "CanvasPackageRemoved"], Stream(app, "board").Select(e => e.Type));
    }

    [Fact]
    public async Task Remove_APackageThatShipsWithCoWork_IsRefused()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;

        var res = await Remove(alex, "plan");

        Assert.Equal((HttpStatusCode.Conflict, 0), (res.StatusCode, Stream(app, "plan").Count));
    }

    [Fact]
    public async Task Remove_BySomeoneWhoIsntAnAdmin_IsForbidden()
    {
        var (app, alex, rosa) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        var res = await Remove(rosa);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task Install_APackageThatWasRemoved_InstallsItAgain()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();
        (await Remove(alex)).EnsureSuccessStatusCode();

        (await Install(alex, ABoard("0.4.0"))).EnsureSuccessStatusCode();

        Assert.Equal("0.4.0", app.Services.GetRequiredService<CanvasPackages>().Find("board")!.Ref.Version);
    }

    [Fact]
    public async Task PackagesList_HasTheShippedOnesAndTheInstalledOneWithWhoInstalledIt()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();

        var list = await alex.Http.GetFromJsonAsync<JsonElement>("/api/canvas-packages");

        var board = list.EnumerateArray().Single(p => p.GetProperty("id").GetString() == "board");
        Assert.Equal(("Alex", false), (board.GetProperty("installedBy").GetString(), board.GetProperty("shipsWithCoWork").GetBoolean()));
    }

    [Fact]
    public async Task PackagesList_LeavesOutARemovedPackage()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();
        (await Remove(alex)).EnsureSuccessStatusCode();

        var list = await alex.Http.GetFromJsonAsync<JsonElement>("/api/canvas-packages");

        Assert.DoesNotContain("board", list.EnumerateArray().Select(p => p.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Sweep_KeepsTheFilesOfAnInstalledPackage()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();
        var blobs = app.Services.GetRequiredService<ArtifactStore>();

        using (var c = app.Sql()) blobs.Sweep(c);

        Assert.True(blobs.Has(app.Sql().ExecuteScalar<string>("SELECT sha256 FROM canvas_package_files WHERE package_id='board' AND path='index.html'")!));
    }

    [Fact]
    public async Task Rebuild_GivesTheSamePackagesAndChoices()
    {
        var (app, alex, _) = await AServerWithAnAdminAndRosa();
        using var _app = app;
        (await Install(alex, ABoard())).EnsureSuccessStatusCode();
        var before = app.Sql().Query<(string, string)>("SELECT id, status FROM canvas_packages").ToList();

        app.Services.GetRequiredService<IEventStore>().RebuildProjections();

        Assert.Equal(before, app.Sql().Query<(string, string)>("SELECT id, status FROM canvas_packages").ToList());
    }
}
