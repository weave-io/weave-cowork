using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>The updater reports what it did (Report update, Report what main has, Report how the updater is set up) with its own token, and the
/// server records it in the stream `hosting`. Reports that would only repeat what the stream says record nothing.</summary>
public class UpdateReportTests
{
    static TestApp AServer() => new(services: s => s.AddSingleton(new BuildVersion(AnUpdater.Running, new DateTimeOffset(2026, 12, 13, 8, 55, 0, TimeSpan.Zero))));

    [Fact]
    public async Task Report_WithoutTheUpdatersToken_IsRefused()
    {
        using var app = AServer();

        var r = await new AnUpdater(app).Send(new { report = "main", behind = 3, passed = 2 }, token: "not-the-updaters-token");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Report_WithAnAdminsSignInInstead_IsRefused()
    {
        using var app = AServer();
        var alex = await app.Setup();

        var r = await alex.Http.PostAsJsonAsync(UpdaterProtocol.Route, new { report = "main", behind = 3, passed = 2 });

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Report_OfAKindNobodyKnows_IsRefused()
    {
        using var app = AServer();

        var r = await new AnUpdater(app).Send(new { report = "rebooted" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ReportWhatMainHas_WithMorePassedThanBehind_IsRefused()
    {
        using var app = AServer();

        var r = await new AnUpdater(app).Send(new { report = "main", behind = 1, passed = 2 });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ReportWhatMainHas_WhenItChanged_RecordsNewerVersionsSeen()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);

        await updater.Main(behind: 3, passed: 2);

        Assert.Equal("NewerVersionsSeen", updater.Recorded()[^1]);
    }

    [Fact]
    public async Task ReportWhatMainHas_WhenNothingChanged_RecordsNothing()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);
        await updater.Main(behind: 3, passed: 2);

        var r = await updater.Main(behind: 3, passed: 2);

        Assert.Empty(r.GetProperty("recorded").EnumerateArray());
    }

    [Fact]
    public async Task ReportHowTheUpdaterIsSetUp_WhenNothingChanged_RecordsNothing()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);
        await updater.SetUp(automatic: true);

        var r = await updater.SetUp(automatic: true);

        Assert.Empty(r.GetProperty("recorded").EnumerateArray());
    }

    [Fact]
    public async Task ReportHowTheUpdaterIsSetUp_WhenAutomaticUpdatesWereTurnedOff_RecordsUpdaterSetUp()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);
        await updater.SetUp(automatic: true);

        var r = await updater.SetUp(automatic: false);

        Assert.Equal(["UpdaterSetUp"], r.GetProperty("recorded").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task ReportUpdate_ThatFailedAfterGoingBack_RecordsTheStepAndItsOutput()
    {
        using var app = AServer();

        await new AnUpdater(app).Failed(output: "$ deploy/sandbox/fetch-gvisor.sh\ntar (child): bzip2: Cannot exec: No such file or directory");

        using var c = app.Sql();
        var failed = JsonDocument.Parse(c.ExecuteScalar<string>("SELECT data FROM events WHERE type='UpdateFailed'")!).RootElement;
        Assert.Equal(("Building the sandbox image", "$ deploy/sandbox/fetch-gvisor.sh\ntar (child): bzip2: Cannot exec: No such file or directory"),
            (failed.GetProperty("step").GetString(), failed.GetProperty("output").GetString()));
    }

    [Fact]
    public async Task ReportStep_WithANumberButNotHowManySteps_IsRefused()
    {
        using var app = AServer();

        var r = await new AnUpdater(app).Send(new { report = "step", from = AnUpdater.Running, to = AnUpdater.Next, step = "Building the web app", number = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ReportStep_NumberedPastHowManySteps_IsRefused()
    {
        using var app = AServer();

        var r = await new AnUpdater(app).Send(new { report = "step", from = AnUpdater.Running, to = AnUpdater.Next, step = "Building the web app", number = 6, of = 5 });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }

    [Fact]
    public async Task ReportStep_OfAnUpdateThatStarted_RecordsUpdateStepReached()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);
        await updater.Started();

        var r = await updater.Step("Building the server and the runner", 2, 5);

        Assert.Equal(["UpdateStepReached"], r.GetProperty("recorded").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task ReportStep_TheStepTheUpdateIsAlreadyOn_RecordsNothing()
    {
        using var app = AServer();
        var updater = new AnUpdater(app);
        await updater.Started();
        await updater.Step("Building the server and the runner", 2, 5);

        var r = await updater.Step("Building the server and the runner", 2, 5);

        Assert.Empty(r.GetProperty("recorded").EnumerateArray());
    }

    [Fact]
    public async Task ReportWhatMainHas_ThatRecordsSomething_TellsTheBrowsers()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var hub = alex.Hub();
        var told = new TaskCompletionSource();
        hub.On<JsonElement>("updates-changed", _ => told.TrySetResult());
        await hub.StartAsync();

        await new AnUpdater(app).Main(behind: 3, passed: 2);

        await told.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await hub.DisposeAsync();
    }
}

/// <summary>A failed step's output is kept only as its last lines, so a long build log can't fill the stream.</summary>
public class FailedOutputTests
{
    [Fact]
    public void LastLines_OfALongOutput_KeepsTheLastFortyLines()
    {
        var output = string.Join('\n', Enumerable.Range(1, 100).Select(i => $"line {i}"));

        var kept = global::CoWork.Server.Hosting.LastLines(output)!.Split('\n');

        Assert.Equal(("line 61", "line 100", 40), (kept[0], kept[^1], kept.Length));
    }

    [Fact]
    public void LastLines_OfOneVeryLongLine_KeepsItsLastCharacters()
    {
        var kept = global::CoWork.Server.Hosting.LastLines(new string('x', 10_000) + "the end");

        Assert.Equal((4000, true), (kept!.Length, kept.EndsWith("the end")));
    }
}
