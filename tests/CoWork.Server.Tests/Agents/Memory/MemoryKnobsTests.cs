using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoWork.Contracts;
using Dapper;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// Memory's knobs (Agents; memory, slice 4; step 13 of mockups/cowork/memory.html): the server's for admins (on, paused, off and forget; the
/// layers in use; the budget; how long a learned memory lasts), a project's for its leads (agents' memories straight away, as suggestions, or not
/// saved; who may edit or forget) and an agent's for whoever answers for it (which layers it starts with; whether it may save). Privacy isn't a
/// knob: the server's settings never show anyone's memories or how many, and turning a layer off deletes its texts.
/// </summary>
public class MemoryKnobsTests
{
    const string Rosas = "Reviews: three findings at most, most severe first.";
    const string Rounding = "Refund rounding is decided: read the library's How refunds are rounded first.";

    // ---- the server's ----

    [Fact]
    public async Task ServerSettings_SomeoneWhoIsntAnAdmin_CantChangeThem()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.ServerKnobs(mode: "paused");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ServerSettings_AsAnAdminReadsThem_ShowOnlyTheKnobsAndNoOnesMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, Rosas);

        var page = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/memory-settings/server");

        Assert.Equal(["budget", "canChange", "layersOff", "lifetime", "mode"], page.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task OffAndForget_DeletesEveryPersonsText()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, Rosas);

        (await w.Alex.ServerKnobs(mode: "off")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.WhereTheDatabaseHolds("three findings at most"));
    }

    [Fact]
    public async Task OffAndForget_ForgetsTheProjectsMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);

        (await w.Alex.ServerKnobs(mode: "off")).EnsureSuccessStatusCode();

        Assert.Empty(await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task TurningThePeopleLayerOff_DeletesPeoplesMemories()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, Rosas);

        (await w.Alex.ServerKnobs(layersOff: ["person"])).EnsureSuccessStatusCode();

        Assert.Empty(w.App.WhereTheDatabaseHolds("three findings at most"));
    }

    [Fact]
    public async Task TurningThePeopleLayerOff_KeepsTheProjectsMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);

        (await w.Alex.ServerKnobs(layersOff: ["person"])).EnsureSuccessStatusCode();

        Assert.Equal([Rounding], await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task Paused_AnAgentsLesson_IsntSaved()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        (await t.W.Alex.ServerKnobs(mode: "paused")).EnsureSuccessStatusCode();

        var (text, error) = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((true, true), (error, text.StartsWith("Memory is paused", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Paused_WhatsKeptStays()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);

        (await w.Alex.ServerKnobs(mode: "paused")).EnsureSuccessStatusCode();

        Assert.Equal([Rounding], await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task Paused_AHarnessSessionStartsWithNothing()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);
        (await w.Alex.ServerKnobs(mode: "paused")).EnsureSuccessStatusCode();

        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher how are refunds rounded?", w);

        Assert.Null(t.First!.Memory);
    }

    [Fact]
    public async Task Budget_OverIt_ListsTheRestByTitleForCowork_recall()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.TwelveLongProjectMemories();
        (await w.Alex.ServerKnobs(budget: 1000)).EnsureSuccessStatusCode();

        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher how are refunds rounded?", w);

        Assert.Contains("More memories, over the budget, by title only", t.First!.Memory);
    }

    [Fact]
    public async Task Lifetime_UntilForgotten_ALearnedMemoryOutlastsItsDaysOfUse()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        t.W.TasksStartedOnLaterDays(10);

        (await t.W.Alex.ServerKnobs(lifetime: "forever")).EnsureSuccessStatusCode();

        Assert.Equal([MemoryWorld.MigrationTrap], await t.W.Sam.Texts("project", t.W.ProjectId));
    }

    // ---- cowork_recall ----

    [Fact]
    public async Task Recall_AMemoryListedOverTheBudget_ReadsIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var ids = await w.TwelveLongProjectMemories();
        (await w.Alex.ServerKnobs(budget: 1000)).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher how are refunds rounded?", w);

        var (text, _) = await McpCall.Tool(w.App, t.Token, "cowork_recall", new { id = ids[^1] });

        Assert.Contains("Lesson 12", text);
    }

    [Fact]
    public async Task Recall_SomeoneElsesOwnMemory_IsAsIfItWerentThere()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, Rosas);
        var rosas = w.App.SavedId();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher review the refunds PR", w);

        var (text, error) = await McpCall.Tool(w.App, t.Token, "cowork_recall", new { id = rosas });

        Assert.Equal((true, $"There's no memory {rosas} that researcher may read here."), (error, text));
    }

    // ---- a project's ----

    [Fact]
    public async Task AsSuggestions_AnAgentsLesson_WaitsForALead()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.RosaLeadsCheckoutApp();
        (await w.Rosa.ProjectKnobs(w.ProjectId, saves: "suggest")).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);

        await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal([MemoryWorld.MigrationTrap], await w.Rosa.WaitingIn("project", w.ProjectId));
    }

    [Fact]
    public async Task AsSuggestions_AContributor_DoesntSeeWhatWaits()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.RosaLeadsCheckoutApp();
        (await w.Rosa.ProjectKnobs(w.ProjectId, saves: "suggest")).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);

        await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Empty(await w.Sam.WaitingIn("project", w.ProjectId));
    }

    [Fact]
    public async Task AsSuggestions_ALeadKeepsOne_EveryAgentInTheProjectHasIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.RosaLeadsCheckoutApp();
        (await w.Rosa.ProjectKnobs(w.ProjectId, saves: "suggest")).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);
        await t.Remember(MemoryWorld.MigrationTrap);

        (await w.Rosa.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();

        Assert.Equal([MemoryWorld.MigrationTrap], await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task NotSaved_AnAgentsLesson_IsRefused()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.RosaLeadsCheckoutApp();
        (await w.Rosa.ProjectKnobs(w.ProjectId, saves: "off")).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);

        var (_, error) = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((true, 0), (error, w.App.Events("MemorySaved").Count + w.App.Events("MemorySuggested").Count));
    }

    [Fact]
    public async Task LeadsOnly_AContributor_CantForgetOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.RosaLeadsCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);
        (await w.Rosa.ProjectKnobs(w.ProjectId, edit: "leads")).EnsureSuccessStatusCode();

        var res = await w.Sam.Http.DeleteAsync($"/api/memory/{w.App.SavedId()}");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ProjectSettings_AContributor_CantChangeThem()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Sam.ProjectKnobs(w.ProjectId, saves: "off");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    // ---- an agent's ----

    [Fact]
    public async Task MaySaveNo_AnAgentsLesson_IsRefused()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await w.Alex.AgentKnobs(w.ResearcherId, maySave: false)).EnsureSuccessStatusCode();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);

        var (_, error) = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((true, 0), (error, w.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task StartsWith_WithTheProjectLayerOffForTheAgent_LeavesTheProjectsMemoryOut()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, Rounding);
        (await w.Alex.AgentKnobs(w.ResearcherId, startsOff: ["project"])).EnsureSuccessStatusCode();

        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher how are refunds rounded?", w);

        Assert.Null(t.First!.Memory);
    }

    [Fact]
    public async Task AgentSettings_SomeoneWhoDoesntAnswerForIt_CantChangeThem()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.AgentKnobs(w.ResearcherId, maySave: false);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    // ---- a runner from before memory ----

    [Fact]
    public async Task Activity_ARunnerThatSaysNoVersion_SaysItNeedsUpdating()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();

        var activity = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/activity");

        Assert.Equal("reviewer", activity.GetProperty("runnersToUpdate")[0].GetProperty("handle").GetString());
    }

    [Fact]
    public async Task Activity_ARunnerFromAfterMemory_SaysNothing()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp(connected: false);
        w.Reviewer.Version = "commit=4f2c9e1ab; date=2026-12-16T18:00:00Z; workspace-view=4";
        await w.Reviewer.Connect();

        var activity = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/activity");

        Assert.Equal(0, activity.GetProperty("runnersToUpdate").GetArrayLength());
    }

    [Fact]
    public async Task Activity_ASandboxImageFromBeforeMemory_TellsTheAdmins()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var (_, create) = await w.Ask(w.Sam, "@researcher CI says duplicate migration 054");
        await using var box = await w.Start(create.Spec, new RunnerVersion("4f2c9e1ab", new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero), 3));
        await Wait.Until(() => w.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM sandboxes WHERE state='running' AND runner_connected_at IS NOT NULL") == 1, "the sandbox's runner to say its version");

        var activity = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/activity");

        Assert.Equal(("researcher", true), (activity.GetProperty("runnersToUpdate")[0].GetProperty("handle").GetString(), activity.GetProperty("runnersToUpdate")[0].GetProperty("sandbox").GetBoolean()));
    }

    [Fact]
    public void TakesMemory_AWorkspaceView3RunnerBuiltAfterMemory_DoesTakeIt()
    {
        var after = new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

        Assert.True(RunnerVersions.TakesMemory("4f2c9e1ab", after, 3));
    }
}

/// <summary>The steps the knobs' tests share.</summary>
static class MemoryKnobsSteps
{
    public static Task<HttpResponseMessage> ServerKnobs(this Person who, string mode = "on", string[]? layersOff = null, int budget = 2000, string lifetime = "doubling") =>
        who.Http.PutAsJsonAsync("/api/memory-settings/server", new { mode, layersOff = layersOff ?? [], budget, lifetime });

    public static Task<HttpResponseMessage> ProjectKnobs(this Person who, long project, string saves = "now", string edit = "anyone") =>
        who.Http.PutAsJsonAsync($"/api/memory-settings/projects/{project}", new { saves, edit });

    public static Task<HttpResponseMessage> AgentKnobs(this Person who, long agent, string[]? startsOff = null, bool maySave = true) =>
        who.Http.PutAsJsonAsync($"/api/memory-settings/agents/{agent}", new { startsOff = startsOff ?? [], maySave });

    public static async Task RosaLeadsCheckoutApp(this TeamAgentWorld w) =>
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/members/{w.Rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

    /// <summary>The texts of what waits to be kept in a layer, as <paramref name="who"/> reads it (empty unless they may keep it).</summary>
    public static async Task<List<string>> WaitingIn(this Person who, string layer, long ownerId)
    {
        var page = await (await who.Layer(layer, ownerId)).Content.ReadFromJsonAsync<JsonElement>();
        return page.GetProperty("waiting").EnumerateArray().Select(m => m.GetProperty("memory").GetProperty("text").GetString()!).ToList();
    }

    /// <summary>Alex tells Checkout app twelve long lessons ("Lesson 1" to "Lesson 12"), about 1,200 tokens in all; their ids, in order.</summary>
    public static async Task<List<string>> TwelveLongProjectMemories(this TeamAgentWorld w)
    {
        var ids = new List<string>();
        foreach (var n in Enumerable.Range(1, 12))
        {
            (await w.Alex.Tell("project", w.ProjectId, $"Lesson {n}: " + string.Concat(Enumerable.Repeat($"refund step {n} checks the ledger before it posts. ", 7)).Trim())).EnsureSuccessStatusCode();
            ids.Add(w.App.SavedId());
        }
        return ids;
    }
}
