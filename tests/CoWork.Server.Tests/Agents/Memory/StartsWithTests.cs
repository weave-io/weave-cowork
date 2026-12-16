using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// What a harness session starts with (Agents; memory, slice 1): the project's memory and the agent's own, sent with the agent's first turn in a
/// thread for its first prompt, and recorded with ids only. The demo: the researcher learns the migration trap in one thread and starts the next
/// one knowing it.
/// </summary>
public class StartsWithTests
{
    [Fact]
    public async Task NextThread_AfterALessonWasLearned_StartsWithIt()
    {
        await using var first = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await first.Remember(MemoryWorld.MigrationTrap);

        await using var next = await ResearcherThread.StartedBy(w => w.Sam, "@researcher add a migration for partial refunds", first.W);

        Assert.Contains(MemoryWorld.MigrationTrap, next.First!.Memory);
    }

    [Fact]
    public async Task FirstThread_WithNothingRemembered_StartsWithNoMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        Assert.Empty(t.W.App.Events("MemoryLoaded"));
    }

    [Fact]
    public async Task NextThread_RecordsWhichMemoriesItStartedWithButNeverTheirText()
    {
        await using var first = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await first.Remember(MemoryWorld.MigrationTrap);
        var id = first.W.App.SavedId();

        await using var next = await ResearcherThread.StartedBy(w => w.Sam, "@researcher add a migration for partial refunds", first.W);

        var loaded = first.W.App.Events("MemoryLoaded").Single();
        Assert.Equal((id, false), (loaded.Data.GetProperty("memoryIds").EnumerateArray().Single().GetString(), loaded.Data.GetRawText().Contains("Migrations are numbered")));
    }

    [Fact]
    public async Task AnyThread_StartsWithWhatWhoeverAnswersForTheAgentToldIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("agent", w.ResearcherId, "In your sandbox bun is in ~/.bun/bin: put it on PATH before bun install.");

        await using var t = await ResearcherThread.StartedBy(x => x.Rosa, "@researcher install the web app's packages", w);

        Assert.Contains("put it on PATH before bun install", t.First!.Memory);
    }

    [Fact]
    public async Task ALaterTurn_StillHasWhatTheFirstStartedWith_NotWhatWasSavedSince()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.W.Alex.Tell("project", t.W.ProjectId, "Refund tests use amounts of 0.50 or more.");
        await t.Box.End();

        await t.W.Sam.Post(t.W.Channel, "@researcher and the second one?", t.Thread);

        Assert.Null((await t.Box.NextDelivery()).Memory);
    }

    [Fact]
    public async Task ExpiredLesson_IsNotStartedWith()
    {
        await using var first = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await first.Remember(MemoryWorld.MigrationTrap);
        first.W.TasksStartedOnLaterDays(8);

        await using var next = await ResearcherThread.StartedBy(w => w.Sam, "@researcher add a migration for partial refunds", first.W);

        Assert.Empty(first.W.App.Events("MemoryLoaded"));
    }

    [Fact]
    public async Task WhatItStartedWith_IsShownToAnyoneWhoSeesTheThread()
    {
        await using var first = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await first.Remember(MemoryWorld.MigrationTrap);
        await using var next = await ResearcherThread.StartedBy(w => w.Sam, "@researcher add a migration for partial refunds", first.W);

        var panel = await first.W.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{next.Thread}/memory");

        var texts = panel.GetProperty("agents")[0].GetProperty("memories").EnumerateArray().Select(m => m.GetProperty("memory").GetProperty("text").GetString());
        Assert.Equal([MemoryWorld.MigrationTrap], texts);
    }

    [Fact]
    public async Task WhatItStartedWith_SomeoneWhoCantSeeTheThread_GetsNotFound()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        var priya = await t.W.App.Join(t.W.Alex, "priya", "Priya");

        var res = await priya.Http.GetAsync($"/api/threads/{t.Thread}/memory");

        Assert.Equal(System.Net.HttpStatusCode.NotFound, res.StatusCode);
    }
}
