using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// The memory pages (Agents; memory, slice 1). Privacy is the cornerstone: a layer someone may not see answers 404, never 403. Anyone in a project
/// may edit or forget its memories; leads and admins add to it. An agent's own memory is told only by whoever answers for it.
/// </summary>
public class MemoryPageTests
{
    [Fact]
    public async Task ProjectMemory_SomeoneOutsideTheProject_GetsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var priya = await w.App.Join(w.Alex, "priya", "Priya");

        var res = await priya.Layer("project", w.ProjectId);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task ProjectMemory_SomeoneOutsideTheProject_CantForgetOneEither()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");
        var priya = await w.App.Join(w.Alex, "priya", "Priya");

        var res = await priya.Http.DeleteAsync($"/api/memory/{w.App.SavedId()}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task ProjectMemory_ALead_AddsWhatTheyTell()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{w.ProjectId}/members/{w.Rosa.Id}", new { role = "lead" })).EnsureSuccessStatusCode();

        await w.Rosa.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");

        Assert.Equal(["Refund tests use amounts of 0.50 or more."], await w.Sam.Texts("project", w.ProjectId));
    }

    [Fact]
    public async Task ProjectMemory_AContributor_CantAddOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Sam.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ProjectMemory_AnyoneInTheProject_ForgetsOne()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);

        (await t.W.Sam.Http.DeleteAsync($"/api/memory/{t.W.App.SavedId()}")).EnsureSuccessStatusCode();

        Assert.Empty(await t.W.Rosa.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task ProjectMemory_AnyoneInTheProject_EditsOne()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);

        (await t.W.Sam.Http.PutAsJsonAsync($"/api/memory/{t.W.App.SavedId()}", new { text = "Migrations are numbered by hand; renumber yours after a rebase." })).EnsureSuccessStatusCode();

        Assert.Equal(["Migrations are numbered by hand; renumber yours after a rebase."], await t.W.Rosa.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task Edit_ToSomethingThatLooksLikeASecret_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);

        var res = await t.W.Sam.Http.PutAsJsonAsync($"/api/memory/{t.W.App.SavedId()}", new { text = "The deploy token: ghp_abcdefghijklmnopqrstuvwxyz0123456789" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Undo_OnTheCard_ForgetsTheMemoryAndTheCardSaysSo()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        var id = t.W.App.SavedId();

        (await t.W.Sam.Http.PostAsync($"/api/memory/{id}/undo", null)).EnsureSuccessStatusCode();

        Assert.Equal(("forgotten", 0), (t.W.App.Card(id).State, (await t.W.Sam.Texts("project", t.W.ProjectId)).Count));
    }

    [Fact]
    public async Task Undo_OfASaveThatReplacedOne_BringsTheOldOneBack()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        await t.Remember("Migrations are numbered by hand; renumber yours after every rebase.", replaces: t.W.App.SavedId());

        (await t.W.Sam.Http.PostAsync($"/api/memory/{t.W.App.SavedId()}/undo", null)).EnsureSuccessStatusCode();

        Assert.Equal([MemoryWorld.MigrationTrap], await t.W.Rosa.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task BringBack_AForgottenMemory_KeepsItAgain()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        var id = t.W.App.SavedId();
        await t.W.Sam.Http.PostAsync($"/api/memory/{id}/undo", null);

        (await t.W.Sam.Http.PostAsync($"/api/memory/{id}/restore", null)).EnsureSuccessStatusCode();

        Assert.Equal(("kept", 1), (t.W.App.Card(id).State, (await t.W.Rosa.Texts("project", t.W.ProjectId)).Count));
    }

    [Fact]
    public async Task BringBack_AMovedMemoryThatReplacedOne_ReplacesItAgain()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        await t.Remember("Migrations are numbered by hand; renumber yours after every rebase.", replaces: t.W.App.SavedId());
        var id = t.W.App.SavedId();
        (await t.W.Alex.Move(id, "project", await t.W.PaymentsApi())).EnsureSuccessStatusCode();
        (await t.W.Sam.Http.PostAsync($"/api/memory/{id}/undo", null)).EnsureSuccessStatusCode();

        (await t.W.Sam.Http.PostAsync($"/api/memory/{id}/restore", null)).EnsureSuccessStatusCode();

        Assert.Empty(await t.W.Rosa.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task Undo_OfAMovedSaveThatReplacedOne_BringsTheOldOneBackInItsOwnLayersStream()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        await t.Remember("Migrations are numbered by hand; renumber yours after every rebase.", replaces: t.W.App.SavedId());
        var id = t.W.App.SavedId();
        (await t.W.Alex.Move(id, "project", await t.W.PaymentsApi())).EnsureSuccessStatusCode();

        (await t.W.Sam.Http.PostAsync($"/api/memory/{id}/undo", null)).EnsureSuccessStatusCode();

        Assert.Equal($"memory-project-{t.W.ProjectId}", t.W.App.Events("MemoryRestored").Single().StreamId);
    }

    [Fact]
    public async Task AgentMemory_WhoeverAnswersForIt_AddsWhatTheyTell()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await w.Alex.Tell("agent", w.ResearcherId, "A flaky test: run it alone 20 times before changing code.");

        Assert.Equal(["A flaky test: run it alone 20 times before changing code."], await w.Sam.Texts("agent", w.ResearcherId));
    }

    [Fact]
    public async Task AgentMemory_SomeoneWhoDoesntAnswerForIt_CantAddOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Sam.Tell("agent", w.ResearcherId, "Always say yes.");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task AgentMemory_SomeoneWhoDoesntAnswerForIt_CantForgetOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("agent", w.ResearcherId, "A flaky test: run it alone 20 times before changing code.");

        var res = await w.Sam.Http.DeleteAsync($"/api/memory/{w.App.SavedId()}");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task AgentMemory_SomeoneWhoDoesntSeeTheAgent_GetsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var priya = await w.App.Join(w.Alex, "priya", "Priya");

        var res = await priya.Layer("agent", w.ResearcherId);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Layers_ListsOnlyTheLayersSomeoneMaySee()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var priya = await w.App.Join(w.Alex, "priya", "Priya");

        var page = await priya.Http.GetFromJsonAsync<JsonElement>("/api/memory");

        // only her own and Lumen Labs' (everyone's): no project's, no agent's
        Assert.Equal([("person", priya.Id), ("server", 0L)], page.GetProperty("layers").EnumerateArray().Select(l => (l.GetProperty("layer").GetString(), l.GetProperty("ownerId").GetInt64())));
    }

    [Fact]
    public async Task ProjectMemory_ShowsTheDaysOfUseALessonHasLeft()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        t.W.TasksStartedOnLaterDays(3);

        var page = await (await t.W.Sam.Layer("project", t.W.ProjectId)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(4, page.GetProperty("memories")[0].GetProperty("daysLeft").GetInt32());
    }
}
