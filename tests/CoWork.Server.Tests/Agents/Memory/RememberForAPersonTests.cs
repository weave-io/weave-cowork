using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using System.Text.Json;
using Dapper;

namespace CoWork.Server.Tests.Agents.Memory;

/// <summary>
/// cowork_remember for a person (Agents; memory, slice 2): what someone tells an agent ("from now on …") goes to their own memory, and so does
/// whatever an agent learns in their direct message (a side conversation is one). A lesson waits for them when they asked to be asked first (the
/// default). Only they see the save: it has no card in the thread, no text in the events, and no row in the thread's tool calls.
/// </summary>
public class RememberForAPersonTests
{
    const string ThreeFindings = "Three findings at most in a review, most severe first.";
    const string ShortSentences = "Rosa is dyslexic: write for her in short sentences and lists.";

    [Fact]
    public async Task Told_InASharedThread_GoesToTheirOwnMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");

        await t.RememberWhatTheySaid(ThreeFindings);

        Assert.Equal([ThreeFindings], await t.W.Rosa.OwnTexts());
    }

    [Fact]
    public async Task Told_InASharedThread_NeverReachesTheProjectsMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");

        await t.RememberWhatTheySaid(ThreeFindings);

        Assert.Empty(await t.W.Sam.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task Told_ForEveryoneInTheProject_GoesToTheProjectsMemory()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher from now on, every review in this project lists at most three findings.");

        await t.Remember(ThreeFindings, "Rosa said so for every review.", kind: "told", forWhom: "project");

        Assert.Equal([ThreeFindings], await t.W.Sam.Texts("project", t.W.ProjectId));
    }

    [Fact]
    public async Task Save_ForAPerson_PostsNoCardInTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");

        await t.RememberWhatTheySaid(ThreeFindings);

        Assert.Equal(0, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM posts WHERE kind='memory'"));
    }

    [Fact]
    public async Task Save_ForAPerson_ShowsItsCardOnlyToThem()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");
        await t.RememberWhatTheySaid(ThreeFindings);

        var rosas = await t.W.Rosa.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{t.Thread}/memory/yours");
        var sams = await t.W.Sam.Http.GetFromJsonAsync<JsonElement>($"/api/threads/{t.Thread}/memory/yours");

        Assert.Equal((1, 0), (rosas.GetProperty("cards").GetArrayLength(), sams.GetProperty("cards").GetArrayLength()));
    }

    [Fact]
    public async Task Save_ForAPerson_IsntRecordedAsAToolCall()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");

        await t.RememberWhatTheySaid(ThreeFindings);

        Assert.Equal(0, t.W.App.Sql().ExecuteScalar<int>("SELECT COUNT(*) FROM events WHERE type='CoworkToolCalled' AND json_extract(data,'$.tool')='cowork_remember'"));
    }

    [Fact]
    public async Task AToolRow_ThatNamesAMemoryTool_IsntShownInTheThread()
    {
        await using var t = await ResearcherThread.StartedBy(w => w.Rosa, "@researcher review #240. From now on: three findings at most.");

        await t.Box.Conn.InvokeAsync("Stream", new CoWork.Contracts.StreamEvent(t.Thread, CoWork.Contracts.StreamKinds.ToolStart, null, ToolId: "call-1",
            Title: "cowork_remember Three findings at most in a review", ToolKind: "other"));
        await t.Box.Say("Noted.");
        await t.Box.End();

        Assert.Empty(t.W.App.WhereTheDatabaseHolds("Three findings at most in a review"));
    }

    [Fact]
    public async Task Learned_InTheirDirectMessage_WaitsForThemToKeepIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var dm = await w.DirectMessage(w.Rosa, "Keep what you write for me short: I'm dyslexic.");

        await dm.Remember(ShortSentences, "Rosa told me in her direct message.");

        Assert.Equal((ShortSentences, 0), (string.Join("|", await w.Rosa.Waiting()), (await w.Rosa.OwnTexts()).Count));
    }

    [Fact]
    public async Task Learned_InTheirDirectMessage_WhenTheyKeepWhatAgentsLearn_IsKeptStraightAway()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.WhatAgentsLearnAboutMe("keep");
        await using var dm = await w.DirectMessage(w.Rosa, "Keep what you write for me short: I'm dyslexic.");

        await dm.Remember(ShortSentences, "Rosa told me in her direct message.");

        Assert.Equal([ShortSentences], await w.Rosa.OwnTexts());
    }

    [Fact]
    public async Task Learned_InTheirDirectMessage_WhenTheySaidNever_IsRefused()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.WhatAgentsLearnAboutMe("never");
        await using var dm = await w.DirectMessage(w.Rosa, "Keep what you write for me short: I'm dyslexic.");

        var (_, error) = await dm.Remember(ShortSentences, "Rosa told me in her direct message.");

        Assert.True(error);
    }

    [Fact]
    public async Task Keep_OfALessonThatWaited_KeepsIt()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await using var dm = await w.DirectMessage(w.Rosa, "Keep what you write for me short: I'm dyslexic.");
        await dm.Remember(ShortSentences, "Rosa told me in her direct message.");

        (await w.Rosa.Http.PostAsync($"/api/memory/{w.App.LastMemoryId()}/keep", null)).EnsureSuccessStatusCode();

        Assert.Equal([ShortSentences], await w.Rosa.OwnTexts());
    }

    [Fact]
    public async Task Learned_InTheirDirectMessage_ForTheProject_StillGoesOnlyToThem()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.WhatAgentsLearnAboutMe("keep");
        await using var dm = await w.DirectMessage(w.Rosa, "The refunds job retries 3 times; we raised it to 5 last week.");

        await dm.Remember("The refunds job retries 5 times since December 2026.", "Rosa said it in her direct message.", forWhom: "project");

        Assert.Equal((0, 1), ((await w.Sam.Texts("project", w.ProjectId)).Count, (await w.Rosa.OwnTexts()).Count));
    }

    [Fact]
    public async Task SideConversation_KeepsTheThreadItWasAboutAsASource()
    {
        await using var w = await TeamAgentWorld.ResearcherInCheckoutApp();
        await w.Rosa.WhatAgentsLearnAboutMe("keep");
        var incident = await w.Rosa.Channel("payments-incident", priv: true);
        var thread = (await w.Rosa.Post(incident, "Northwind's refunds are paused until 5 January.")).GetProperty("id").GetInt64();
        await using var side = await w.SideConversation(w.Rosa, thread, "What should I tell Northwind?");

        await side.Remember("Rosa wants a draft reply before anything is sent to a customer.", "Rosa asked for one in this conversation.");

        var page = await (await w.Rosa.YoursOf(w.Rosa)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["#payments-incident"], page.GetProperty("memories")[0].GetProperty("learnedIn").EnumerateArray().Select(s => s.GetString()));
    }
}
