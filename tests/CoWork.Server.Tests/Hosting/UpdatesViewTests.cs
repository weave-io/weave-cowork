using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Hosting;

/// <summary>Updates, the admins' view of which version runs and what its updater did (mockups/cowork/updates.html, steps 2 to 4 and 6).</summary>
public class UpdatesViewTests
{
    static TestApp AServer() => new(services: s => s.AddSingleton(new BuildVersion(AnUpdater.Running, new DateTimeOffset(2026, 12, 13, 8, 55, 0, TimeSpan.Zero))));

    static async Task<JsonElement> UpdatesAs(Person p) => await p.Http.GetFromJsonAsync<JsonElement>(UpdaterProtocol.Route);
    static string Kind(JsonElement updates) => updates.GetProperty("state").GetProperty("kind").GetString()!;

    [Fact]
    public async Task Updates_ForSomeoneWhoIsNoAdmin_IsRefused()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var rosa = await app.Join(alex, "rosa", "Rosa");

        var r = await rosa.Http.GetAsync(UpdaterProtocol.Route);

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Updates_WhenNoUpdaterHasReported_SaysNoUpdaterReports()
    {
        using var app = AServer();
        var alex = await app.Setup();

        Assert.Equal("none", Kind(await UpdatesAs(alex)));
    }

    [Fact]
    public async Task Updates_WhenMainHasNothingNewer_SaysUpToDate()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Main(behind: 0, passed: 0, newest: null);

        Assert.Equal("up-to-date", Kind(await UpdatesAs(alex)));
    }

    [Fact]
    public async Task Updates_WhenMainHasMoved_SaysHowFarBehindAndHowManyPassed()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Main(behind: 3, passed: 2);

        var state = (await UpdatesAs(alex)).GetProperty("state");

        Assert.Equal(("behind", 3, 2, AnUpdater.Next), (state.GetProperty("kind").GetString(), state.GetProperty("behind").GetInt32(),
            state.GetProperty("passed").GetInt32(), state.GetProperty("newest").GetString()));
    }

    [Fact]
    public async Task Updates_WithAutomaticUpdatesOff_SaysTheyAreOff()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp(automatic: false);
        await updater.Main(behind: 12, passed: 11);

        Assert.Equal("off", Kind(await UpdatesAs(alex)));
    }

    [Fact]
    public async Task Updates_WhileAnUpdateRuns_SaysWhichVersionItUpdatesTo()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Started(to: AnUpdater.Next);

        var state = (await UpdatesAs(alex)).GetProperty("state");

        Assert.Equal(("updating", AnUpdater.Next), (state.GetProperty("kind").GetString(), state.GetProperty("to").GetString()));
    }

    [Fact]
    public async Task Updates_WhileAnUpdateRuns_SaysTheStepItIsOnAndItsNumberOutOfHowMany()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.Started();
        await updater.Step("Building the web app", 1, 5);
        await updater.Step("Building the server and the runner", 2, 5);

        var state = (await UpdatesAs(alex)).GetProperty("state");

        Assert.Equal(("Building the server and the runner", 2, 5),
            (state.GetProperty("step").GetString(), state.GetProperty("number").GetInt32(), state.GetProperty("of").GetInt32()));
    }

    [Fact]
    public async Task Updates_WhileAnUpdateRuns_SaysSinceWhenItIsOnItsStep()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.Started();
        await updater.Step("Building the server and the runner", 2, 5);
        var reached = StepReachedAt(app);

        var state = (await UpdatesAs(alex)).GetProperty("state");

        Assert.Equal(reached, state.GetProperty("stepAt").GetInt64());
    }

    static long StepReachedAt(TestApp app)
    {
        using var c = app.Sql();
        return Dapper.SqlMapper.ExecuteScalar<long>(c, "SELECT occurred_at FROM events WHERE type='UpdateStepReached'");
    }

    [Fact]
    public async Task Updates_AStepOfAnUpdateWhoseStartNeverArrived_ShowsItUpdating()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);

        await updater.Step("Building the sandbox image", 3, 5);

        var state = (await UpdatesAs(alex)).GetProperty("state");
        Assert.Equal(("updating", "Building the sandbox image"), (state.GetProperty("kind").GetString(), state.GetProperty("step").GetString()));
    }

    [Fact]
    public async Task Updates_AnUpdateThatFailedAfterItsSteps_IsOneUpdate()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.Started();
        await updater.Step("Building the web app", 1, 5);
        await updater.Step("Building the sandbox image", 3, 5);
        await updater.Failed();

        var recent = (await UpdatesAs(alex)).GetProperty("recent").EnumerateArray().Select(u => u.GetProperty("outcome").GetString());

        Assert.Equal(["failed"], recent);
    }

    [Fact]
    public async Task Updates_AfterTwoFailedUpdates_SaysFailingWithTwoTries()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Failed(to: AnUpdater.Next);
        await updater.Failed(to: AnUpdater.After);

        var state = (await UpdatesAs(alex)).GetProperty("state");

        Assert.Equal(("failing", 2), (state.GetProperty("kind").GetString(), state.GetProperty("tries").GetInt32()));
    }

    [Fact]
    public async Task Updates_AfterAFailedUpdateAndThenOneThatWorked_NoLongerSaysFailing()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Failed(to: AnUpdater.Next);
        await updater.Started(to: AnUpdater.After);
        await updater.Updated(to: AnUpdater.After);

        Assert.NotEqual("failing", Kind(await UpdatesAs(alex)));
    }

    [Fact]
    public async Task Updates_AnUpdateSaidToStartTwice_IsOneUpdate()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Started(to: AnUpdater.Next);
        await updater.Started(to: AnUpdater.Next);
        await updater.Failed(to: AnUpdater.Next);

        var recent = (await UpdatesAs(alex)).GetProperty("recent").EnumerateArray().Select(u => u.GetProperty("outcome").GetString());

        Assert.Equal(["failed"], recent);
    }

    [Fact]
    public async Task Updates_RecentUpdates_EndWithHowEachEndedNewestFirst()
    {
        using var app = AServer();
        var alex = await app.Setup();
        var updater = new AnUpdater(app);
        await updater.SetUp();
        await updater.Failed(to: AnUpdater.Next);
        await updater.Started(to: AnUpdater.After);
        await updater.Updated(to: AnUpdater.After);

        var recent = (await UpdatesAs(alex)).GetProperty("recent").EnumerateArray().Select(u => (u.GetProperty("to").GetString(), u.GetProperty("outcome").GetString()));

        Assert.Equal([(AnUpdater.After, "updated"), (AnUpdater.Next, "failed")], recent);
    }
}

/// <summary>Update trouble: while updates fail, admins see a bar across the app and a dot on the server menu (decision 4). It rides on the
/// bootstrap, as the pools notice does.</summary>
public class UpdateTroubleTests
{
    static readonly BuildVersion Running = new(AnUpdater.Running, new DateTimeOffset(2026, 12, 13, 8, 55, 0, TimeSpan.Zero));

    static TestApp AServerBuiltAs(BuildVersion v, string? existingDb = null) => new(existingDb: existingDb, services: s => s.AddSingleton(v));
    static async Task<JsonElement> TroubleFor(Person p) => (await p.Http.GetFromJsonAsync<JsonElement>("/api/bootstrap")).GetProperty("updates");

    [Fact]
    public async Task Bootstrap_ForAnAdminWhileUpdatesFail_SaysSinceWhenAndHowManyTries()
    {
        using var app = AServerBuiltAs(Running);
        var alex = await app.Setup();
        await new AnUpdater(app).Failed();

        var trouble = await TroubleFor(alex);

        Assert.Equal((1, AnUpdater.Running), (trouble.GetProperty("tries").GetInt32(), trouble.GetProperty("stillOn").GetProperty("commit").GetString()));
    }

    [Fact]
    public async Task Bootstrap_ForSomeoneWhoIsNoAdminWhileUpdatesFail_SaysNothing()
    {
        using var app = AServerBuiltAs(Running);
        var alex = await app.Setup();
        var rosa = await app.Join(alex, "rosa", "Rosa");
        await new AnUpdater(app).Failed();

        Assert.Equal(JsonValueKind.Null, (await TroubleFor(rosa)).ValueKind);
    }

    [Fact]
    public async Task Bootstrap_AfterTheServerStartsOnANewerVersion_HasNoUpdateTrouble()
    {
        using var first = AServerBuiltAs(Running);
        await first.Setup();
        await new AnUpdater(first).Failed();
        first.Stop();

        using var again = AServerBuiltAs(new BuildVersion(AnUpdater.After, null), existingDb: first.DbPath);
        var alex = await again.SignIn("alex");

        Assert.Equal(JsonValueKind.Null, (await TroubleFor(alex)).ValueKind);
    }
}
