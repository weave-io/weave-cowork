using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// Memory › Yours (Agents; memory, slice 2): a person's own memory is theirs alone. Nobody else, admins included, can read it, count it, change it
/// or export it, or even tell whether it has anything in it: every route about it answers 404 to anyone else, as for a memory that isn't there.
/// </summary>
public class YourMemoryTests
{
    const string ThreeFindings = "Three findings at most in a review, most severe first: Rosa reads them on her phone.";

    static async Task<TeamAgentWorld> RosaToldTheResearcherSomething()
    {
        var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        (await w.Rosa.Tell("person", w.Rosa.Id, ThreeFindings)).EnsureSuccessStatusCode();
        return w;
    }

    [Fact]
    public async Task Yours_ShowsYourOwnMemories()
    {
        await using var w = await RosaToldTheResearcherSomething();

        Assert.Equal([ThreeFindings], await w.Rosa.OwnTexts());
    }

    [Fact]
    public async Task Yours_AskedForBySomeoneElse_IsNotFound()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var res = await w.Sam.YoursOf(w.Rosa);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Yours_AskedForByAnAdmin_IsNotFound()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var res = await w.Alex.YoursOf(w.Rosa);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Yours_OfSomeoneWithNothingInIt_LooksTheSameToAnAdminAsOneWithMemories()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var full = await (await w.Alex.YoursOf(w.Rosa)).Content.ReadAsStringAsync();
        var empty = await (await w.Alex.YoursOf(w.Sam)).Content.ReadAsStringAsync();

        Assert.Equal(empty, full);
    }

    [Fact]
    public async Task Layers_ForAnAdmin_ListNobodyElsesOwnMemory()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var page = await w.Alex.Http.GetFromJsonAsync<JsonElement>("/api/memory");

        var persons = page.GetProperty("layers").EnumerateArray().Where(l => l.GetProperty("layer").GetString() == "person").Select(l => l.GetProperty("ownerId").GetInt64());
        Assert.Equal([w.Alex.Id], persons);
    }

    [Fact]
    public async Task Forget_OfSomeoneElsesMemory_ByAnAdmin_IsNotFound()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var res = await w.Alex.Http.DeleteAsync($"/api/memory/{w.App.LastMemoryId()}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Edit_OfSomeoneElsesMemory_IsNotFound()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var res = await w.Sam.Http.PutAsJsonAsync($"/api/memory/{w.App.LastMemoryId()}", new { text = "Ten findings, please." });

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Tell_IntoSomeoneElsesMemory_IsNotFound()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();

        var res = await w.Alex.Tell("person", w.Rosa.Id, "Rosa likes long reviews.");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task MarkFineInSharedThreads_OnSomeoneElsesMemory_IsNotFound()
    {
        await using var w = await RosaToldTheResearcherSomething();

        var res = await w.Alex.Http.PutAsJsonAsync($"/api/memory/{w.App.LastMemoryId()}/shared", new { shared = true });

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Export_HasYourMemoriesAndNobodyElses()
    {
        await using var w = await RosaToldTheResearcherSomething();
        (await w.Sam.Tell("person", w.Sam.Id, "Sam wants code samples in TypeScript.")).EnsureSuccessStatusCode();

        var export = await w.Rosa.Http.GetFromJsonAsync<JsonElement>("/api/me/memory/export");

        Assert.Equal([ThreeFindings], export.GetProperty("memories").EnumerateArray().Select(m => m.GetProperty("text").GetString()));
    }

    [Fact]
    public async Task ForgetEverythingAboutMe_LeavesYourMemoryEmpty()
    {
        await using var w = await RosaToldTheResearcherSomething();

        (await w.Rosa.Http.DeleteAsync("/api/me/memory")).EnsureSuccessStatusCode();

        Assert.Empty(await w.Rosa.OwnTexts());
    }

    [Fact]
    public async Task Forget_OfYourMemory_LeavesItsTextNowhereInTheDatabase()
    {
        await using var w = await RosaToldTheResearcherSomething();

        (await w.Rosa.Http.DeleteAsync($"/api/memory/{w.App.LastMemoryId()}")).EnsureSuccessStatusCode();

        Assert.Empty(w.App.WhereTheDatabaseHolds("Rosa reads them on her phone"));
    }

    [Fact]
    public async Task Save_OfYourMemory_PutsNoneOfItsTextInTheEvents()
    {
        await using var w = await RosaToldTheResearcherSomething();

        Assert.DoesNotContain("events", w.App.WhereTheDatabaseHolds("Rosa reads them on her phone"));
    }

    [Fact]
    public async Task BringBack_OfAForgottenMemoryOfYours_IsRefused_ItsTextIsGone()
    {
        await using var w = await RosaToldTheResearcherSomething();
        var id = w.App.LastMemoryId();
        (await w.Rosa.Http.DeleteAsync($"/api/memory/{id}")).EnsureSuccessStatusCode();

        var res = await w.Rosa.Http.PostAsync($"/api/memory/{id}/restore", null);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Settings_SayWhatAgentsMayLearnAboutYou_AskFirstUnlessYouChange()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.WhatAgentsLearnAboutMe("never");

        var rosas = await (await w.Rosa.YoursOf(w.Rosa)).Content.ReadFromJsonAsync<JsonElement>();
        var sams = await (await w.Sam.YoursOf(w.Sam)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(("never", "ask"), (rosas.GetProperty("learn").GetString(), sams.GetProperty("learn").GetString()));
    }
}
