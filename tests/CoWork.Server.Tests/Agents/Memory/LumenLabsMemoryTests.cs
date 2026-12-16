using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// Lumen Labs' memory (Agents; memory, slice 4): the server's own layer, which every agent everywhere starts with. Only admins add, keep, edit or
/// forget its memories; agents' lessons from a public channel outside any project, and people's "Remember for Lumen Labs", wait for an admin as
/// suggestions, which only admins see. The demo: "Alex makes a lesson learned in two projects Lumen Labs' memory, and every project starts with it."
/// </summary>
public class LumenLabsMemoryTests
{
    const string Dates = "Write dates as 16 Dec 2026, never 12/16.";
    const string ShardLesson = "CI cancels a shard at its time limit: rerun the failed jobs before looking for a bug in the code.";
    const string ShardLessonAgain = "A CI shard cancelled at the time limit isn't a failure: rerun the failed jobs before looking for a bug.";

    [Fact]
    public async Task LumenLabsMemory_AnAdmin_AddsWhatTheyTell()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        (await w.Alex.Tell("server", 0, Dates)).EnsureSuccessStatusCode();

        Assert.Equal([Dates], await w.Sam.Texts("server", 0));
    }

    [Fact]
    public async Task LumenLabsMemory_SomeoneWhoIsntAnAdmin_CantAddOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Rosa.Tell("server", 0, Dates);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task LumenLabsMemory_SomeoneWhoIsntAnAdmin_CantForgetOne()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("server", 0, Dates);

        var res = await w.Rosa.Http.DeleteAsync($"/api/memory/{w.App.SavedId()}");

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task MemoryPage_ListsLumenLabsMemoryForEveryone()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var priya = await w.App.Join(w.Alex, "priya", "Priya");

        Assert.Contains("server-0", await priya.Layers());
    }

    [Fact]
    public async Task StartsWith_AThreadInAProject_StartsWithLumenLabsMemory()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("server", 0, Dates);

        await using var t = await ResearcherThread.StartedBy(x => x.Sam, "@researcher what's the refund rounding rule?", w);

        Assert.Contains(Dates, t.First!.Memory);
    }

    [Fact]
    public async Task Remember_InAPublicChannelOutsideAnyProject_SuggestsItForLumenLabs()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await w.ReviewerWorksOn("@reviewer which CI job is slow?");

        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = ShardLesson, how = "#77 went green when rerun." }, root);

        Assert.Equal(("memory-server", "MemorySuggested"), (w.App.Events("MemorySuggested").Single().StreamId, w.App.Events("MemorySuggested").Single().Type));
    }

    [Fact]
    public async Task Suggestion_ForLumenLabs_IsntLoadedUntilAnAdminKeepsIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await w.ReviewerWorksOn("@reviewer which CI job is slow?");
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = ShardLesson, how = "#77 went green when rerun." }, root);

        await w.Alex.Post(w.Channel, "@reviewer and the next one?");

        Assert.DoesNotContain(ShardLesson, (await w.Reviewer.NextDelivery()).Memory ?? "");
    }

    [Fact]
    public async Task Suggestion_ForLumenLabs_SomeoneWhoIsntAnAdmin_DoesntSeeIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await w.ReviewerWorksOn("@reviewer which CI job is slow?");
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = ShardLesson, how = "#77 went green when rerun." }, root);

        var page = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/memory/server/0");

        Assert.Equal(0, page.GetProperty("waiting").GetArrayLength());
    }

    [Fact]
    public async Task Suggestion_ForLumenLabs_SomeoneWhoIsntAnAdmin_CantKeepIt()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await w.ReviewerWorksOn("@reviewer which CI job is slow?");
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = ShardLesson, how = "#77 went green when rerun." }, root);

        var res = await w.Rosa.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Keep_ASuggestionForLumenLabs_ByAnAdmin_KeepsItForEveryone()
    {
        await using var w = await PersonalAgentWorld.ReviewerInCheckoutApp();
        var root = await w.ReviewerWorksOn("@reviewer which CI job is slow?");
        await McpCall.Tool(w.App, w.Reviewer.Token, "cowork_remember", new { text = ShardLesson, how = "#77 went green when rerun." }, root);

        (await w.Alex.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();

        Assert.Equal([ShardLesson], await w.Rosa.Texts("server", 0));
    }

    [Fact]
    public async Task SuggestForLumenLabs_TheSameLessonSavedInTwoProjects_SuggestsItToTheAdmins()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        await w.TheSameLessonInTwoProjects();

        Assert.Equal(ShardLessonAgain, await w.SuggestedForLumenLabs());
    }

    [Fact]
    public async Task MakeItLumenLabs_ALessonLearnedInTwoProjects_ReplacesBothProjectMemories()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        var payments = await w.TheSameLessonInTwoProjects();
        await w.SuggestedForLumenLabs();

        (await w.Alex.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();

        Assert.Equal((0, 0), ((await w.Sam.Texts("project", w.ProjectId)).Count, (await w.Sam.Texts("project", payments)).Count));
    }

    [Fact]
    public async Task MakeItLumenLabs_ANewThreadInAThirdProject_StartsWithIt()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp(slots: 3);
        await w.TheSameLessonInTwoProjects();
        await w.SuggestedForLumenLabs();
        (await w.Alex.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();
        var (_, channel) = await w.ThirdProject();

        var t = await w.ResearcherAsked(w.Rosa, channel, "@researcher why is the build red?");

        Assert.Contains(ShardLessonAgain, t.First!.Memory);
    }

    [Fact]
    public async Task KeepInProjects_ALessonLearnedInTwoProjects_IsntSuggestedAgain()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.TheSameLessonInTwoProjects();
        await w.SuggestedForLumenLabs();
        (await w.Alex.Http.DeleteAsync($"/api/memory/{w.App.LastMemoryId()}")).EnsureSuccessStatusCode();

        var again = SuggestForLumenLabs.Run(w.App.Services.GetRequiredService<Db>(), w.App.Services.GetRequiredService<IEventStore>());

        Assert.Equal(0, again);
    }

    [Fact]
    public async Task RememberForLumenLabs_ByWhoeverItBelongsTo_WaitsForAnAdminWithItsTextOutOfTheEvents()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, "Reviews: three findings at most, most severe first.");

        (await w.Rosa.Move(w.App.SavedId(), "server", 0)).EnsureSuccessStatusCode();

        Assert.Equal((1, false), (w.App.Events("MemorySuggested").Count, w.App.WhereTheDatabaseHolds("three findings at most").Contains("events")));
    }

    [Fact]
    public async Task RememberForLumenLabs_KeptByAnAdmin_TakesThePlaceOfTheirOwn()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, "Reviews: three findings at most, most severe first.");
        await w.Rosa.Move(w.App.SavedId(), "server", 0);

        (await w.Alex.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();

        Assert.Empty(await w.Rosa.OwnTexts());
    }

    [Fact]
    public async Task ForgetEverythingAboutMe_WithASuggestionForLumenLabsWaiting_DeletesItsText()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.Tell("person", w.Rosa.Id, "Reviews: three findings at most, most severe first.");
        await w.Rosa.Move(w.App.SavedId(), "server", 0);

        (await w.Rosa.Http.DeleteAsync("/api/me/memory")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.WhereTheDatabaseHolds("three findings at most"));
    }

    [Fact]
    public async Task Move_AnAdminMovesAProjectMemoryIntoLumenLabs_EveryoneSeesIt()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Sam, "@researcher CI says duplicate migration 054");
        await t.Remember(MemoryWorld.MigrationTrap);
        var priya = await t.W.App.Join(t.W.Alex, "priya", "Priya");

        (await t.W.Alex.Move(t.W.App.SavedId(), "server", 0)).EnsureSuccessStatusCode();

        Assert.Equal([MemoryWorld.MigrationTrap], await priya.Texts("server", 0));
    }

    [Fact]
    public async Task Move_APrivateChannelsMemoryIntoLumenLabs_IsRefused()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var t = await w.InPaymentsIncident();
        await t.Remember("Northwind's refunds are paused until 5 January: don't retry them.", how: "Rosa said the retries must stop.");
        await w.JoinsPaymentsIncident(w.Alex);

        var res = await w.Alex.Move(w.App.SavedId(), "server", 0);

        Assert.Equal((HttpStatusCode.BadRequest, 0), (res.StatusCode, (await w.Alex.Texts("server", 0)).Count));
    }

    [Fact]
    public async Task Move_AProjectMemoryIntoYourOwn_KeepsItsTextOutOfTheEventsFromThen()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");

        (await w.Sam.Move(w.App.SavedId(), "person", w.Sam.Id)).EnsureSuccessStatusCode();

        Assert.Equal(["Refund tests use amounts of 0.50 or more."], await w.Sam.OwnTexts());
    }

    [Fact]
    public async Task Move_IntoSomeoneElsesOwnMemory_IsNotFound()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Alex.Tell("project", w.ProjectId, "Refund tests use amounts of 0.50 or more.");

        var res = await w.Sam.Move(w.App.SavedId(), "person", w.Rosa.Id);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}

/// <summary>The steps the Lumen Labs memory tests share.</summary>
static class LumenLabsSteps
{
    /// <summary>Alex asks the reviewer (his personal agent) <paramref name="text"/> in #checkout-app, a public channel outside any project; the
    /// thread is its root post.</summary>
    public static async Task<long> ReviewerWorksOn(this PersonalAgentWorld w, string text)
    {
        var root = (await w.Alex.Post(w.Channel, text)).GetProperty("id").GetInt64();
        await w.Reviewer.NextDelivery();
        return root;
    }

    /// <summary>The researcher learns the same CI lesson in Checkout app and in Payments API, in other words each time; the Payments API project.</summary>
    public static async Task<long> TheSameLessonInTwoProjects(this TeamAgentWorld w)
    {
        // each thread's sandbox keeps running: disposing a thread would end the world
        var first = await ResearcherThread.StartedBy(x => x.Sam, "@researcher the refunds PR is red", w);
        await first.Remember("CI cancels a shard at its time limit: rerun the failed jobs before looking for a bug in the code.", how: "#188 went green when rerun.");
        var payments = await w.PaymentsApi();
        var channel = w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='payments'");
        var second = await w.ResearcherAsked(w.Sam, channel, "@researcher the payouts PR is red");
        await second.Remember("A CI shard cancelled at the time limit isn't a failure: rerun the failed jobs before looking for a bug.", how: "#77 went green when rerun.");
        return payments;
    }

    /// <summary>The text the automation suggested for Lumen Labs, once it has.</summary>
    public static async Task<string> SuggestedForLumenLabs(this TeamAgentWorld w)
    {
        await Wait.Until(() => w.App.Events("MemorySuggested").Any(e => e.StreamId == "memory-server"), "a suggestion for the server's memory");
        return w.App.Sql().ExecuteScalar<string>("SELECT text FROM memories WHERE layer='server' AND state='suggested'")!;
    }

    /// <summary>Alex makes a third project, "Tax service", with Rosa and its channel #tax, and enables the researcher there.</summary>
    public static async Task<(long Project, long Channel)> ThirdProject(this TeamAgentWorld w)
    {
        var p = await w.Alex.Http.PostAsJsonAsync("/api/projects", new { name = "Tax service", about = "EU tax", memberIds = new[] { w.Rosa.Id },
            folder = new { kind = "repository", name = "tax", url = "/srv/git/tax.git", branch = "main" }, channels = new[] { new { name = "tax", kind = "text" } } });
        var project = (await p.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await w.Alex.Http.PutAsJsonAsync($"/api/projects/{project}/agents/{w.ResearcherId}", new { takesWorkFrom = "members" })).EnsureSuccessStatusCode();
        return (project, w.App.Sql().ExecuteScalar<long>("SELECT id FROM channels WHERE name='tax'"));
    }

    /// <summary><paramref name="who"/> asks the researcher <paramref name="text"/> in <paramref name="channel"/>; its sandbox starts and the runner has the message.</summary>
    public static async Task<ResearcherThread> ResearcherAsked(this TeamAgentWorld w, Person who, long channel, string text)
    {
        var thread = (await who.Post(channel, text)).GetProperty("id").GetInt64();
        var create = await w.Pool.Next<CoWork.Contracts.CreateSandbox>();
        var box = await w.Start(create.Spec);
        return new ResearcherThread(w, thread, box) { First = await box.NextDelivery() };
    }
}
