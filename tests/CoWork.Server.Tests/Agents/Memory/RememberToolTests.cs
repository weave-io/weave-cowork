using System.Net.Http.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// cowork_remember and cowork_forget (Agents; memory, slice 1): an agent keeps a lesson where it learned it. A thread in a channel everyone in
/// the project may see keeps it in the project's memory, with a card in the thread; anywhere else nothing is saved yet, and the agent hears why.
/// </summary>
public class RememberToolTests
{
    [Fact]
    public async Task Remember_InAChannelEveryoneInTheProjectSees_KeepsItInTheProjectsMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        await t.Remember(MemoryWorld.MigrationTrap);

        var saved = t.W.App.Events("MemorySaved").Single();
        Assert.Equal(($"memory-project-{t.W.ProjectId}", "learned", MemoryWorld.MigrationTrap, (long?)t.W.ResearcherId),
            (saved.StreamId, saved.Str("kind"), saved.Str("text"), saved.ActorId));
    }

    [Fact]
    public async Task Remember_InAThread_ShowsACardThereWithTheMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((MemoryWorld.MigrationTrap, "kept"), t.W.App.Card(t.W.App.SavedId()));
    }

    [Fact]
    public async Task Remember_KeepsHowTheAgentKnows()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        await t.Remember(MemoryWorld.MigrationTrap, how: "#212 and #216 both added 054; renumbered to 055 and CI passed.");

        Assert.Equal("#212 and #216 both added 054; renumbered to 055 and CI passed.", t.W.App.Events("MemorySaved").Single().Str("how"));
    }

    [Fact]
    public async Task Remember_ALessonWithoutSayingHowItKnows_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        var refused = await t.Remember(MemoryWorld.MigrationTrap, how: "learned");

        Assert.Equal((true, 0), (refused.Error, t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_ALesson_LastsSevenDaysOfUse()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal(7, t.W.App.Events("MemorySaved").Single().LongOrNull("lifetime"));
    }

    [Fact]
    public async Task Remember_WhatThePersonSaid_IsToldByThemAndNeverExpires()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher from now on put the Linear issue in every commit message");

        await t.Remember("Put the Linear issue (CHK-…) in every commit message.", kind: "told");

        var saved = t.W.App.Events("MemorySaved").Single();
        Assert.Equal(("told", (long?)t.W.Sam.Id, (long?)null), (saved.Str("kind"), saved.LongOrNull("toldBy"), saved.LongOrNull("lifetime")));
    }

    [Fact]
    public async Task Remember_InAPrivateChannel_IsRefusedForNowWithTheReason()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var incident = (await (await w.Rosa.Http.PostAsJsonAsync("/api/channels", new { name = "payments-incident", isPrivate = true, projectId = w.ProjectId })).Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt64();
        (await w.Rosa.Http.PutAsync($"/api/channels/{incident}/members/{w.ResearcherId}", null)).EnsureSuccessStatusCode();
        var thread = (await w.Rosa.Post(incident, "@researcher stop the retries for Northwind")).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CoWork.Contracts.CreateSandbox>();
        await using var t = new ResearcherThread(w, thread, await w.Start(create.Spec));
        await t.Box.NextDelivery();

        var refused = await t.Remember("Northwind's refunds are paused until 5 Jan; don't retry failed ones.");

        Assert.Equal((true, 0), (refused.Error && refused.Text.Contains("private channel"), t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_InAChannelOutsideAnyProject_IsRefused()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher CI says duplicate migration 054", w);
        w.App.Sql().Execute("UPDATE channels SET project_id=NULL WHERE id=@c", new { c = w.Channel });

        var refused = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal("#checkout-app isn't in a project, so there's no project memory to keep this in. Nothing was saved.", refused.Text);
    }

    [Fact]
    public async Task Remember_MoreThanFourHundredCharacters_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        var refused = await t.Remember(new string('x', 401));

        Assert.Equal((true, 0), (refused.Error, t.W.App.Events("MemorySaved").Count));
    }

    [Theory]
    [InlineData("The staging deploy key is sk-live-4f8a9b2c3d4e5f6a7b8c9d0e")]
    [InlineData("Use password: hunter2-lumen for the test database")]
    [InlineData("CI pushes with ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    public async Task Remember_TextThatLooksLikeASecret_IsRefused(string secret)
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");

        var refused = await t.Remember(secret);

        Assert.Equal((true, 0), (refused.Error, t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_AFullLayer_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        for (var i = 0; i < MemoryRules.ProjectCap; i++) await t.W.Alex.Tell("project", t.W.ProjectId, $"Fact number {i} about checkout.");

        var refused = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((true, MemoryRules.ProjectCap), (refused.Error && refused.Text.Contains("is full"), t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_AFullLayerReplacingOne_TakesItsPlace()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        for (var i = 0; i < MemoryRules.ProjectCap; i++) await t.W.Alex.Tell("project", t.W.ProjectId, $"Fact number {i} about checkout.");
        var oldest = t.W.App.Events("MemorySaved").First().Str("memoryId");

        await t.Remember(MemoryWorld.MigrationTrap, replaces: oldest);

        Assert.Equal(oldest, t.W.App.Events("MemoryReplaced").Single().Str("memoryId"));
    }

    [Fact]
    public async Task Remember_TheSameTextAgain_SavesNothingNew()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);

        var again = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((false, 1), (again.Error, t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Remember_ALessonLearnedAgainAfterItExpired_LastsTwiceAsLong()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        t.W.TasksStartedOnLaterDays(8);

        await t.Remember("Migration numbers clash after a rebase: check main's last number and renumber yours by hand.");

        var again = t.W.App.Events("MemorySaved").Last();
        Assert.Equal((14L, true), (again.LongOrNull("lifetime"), again.Bool("learnedAgain")));
    }

    [Fact]
    public async Task Remember_OutsideATurn_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Box.End();
        await Wait.Until(() => t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM open_turns") == 0, "the turn to end");

        var refused = await t.Remember(MemoryWorld.MigrationTrap);

        Assert.Equal((true, 0), (refused.Error, t.W.App.Events("MemorySaved").Count));
    }

    [Fact]
    public async Task Forget_AProjectMemory_IsForgottenByTheAgent()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);

        await McpCall.Tool(t.W.App, t.Token, "cowork_forget", new { id = t.W.App.SavedId() });

        Assert.Empty(await t.W.Sam.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task Forget_AnAgentsOwnMemory_IsRefused()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.W.Alex.Tell("agent", t.W.ResearcherId, "Put bun on PATH before bun install.");

        var refused = await McpCall.Tool(t.W.App, t.Token, "cowork_forget", new { id = t.W.App.SavedId() });

        Assert.Equal((true, 0), (refused.Error, t.W.App.Events("MemoryForgotten").Count));
    }
}
